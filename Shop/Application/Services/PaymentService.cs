using Shop.Application.Contracts;
using Shop.Domain.Contracts;
using Shop.Domain.Entities;
using Shop.Domain.Enums;
using Shop.Domain.Exceptions;
using Shop.Domain.ValueObjects;

namespace Shop.Application.Services;

public class PaymentService(
    IPaymentRepository paymentRepository,
    IBasketRepository basketRepository,
    IPaymentProvider provider,
    IPurchaseService purchaseService,
    ILogger<PaymentService> logger)
    : IPaymentService
{
    private const int MostTries = 3;

    /// <summary>How long customers can see that a payment gave no order.</summary>
    private static readonly TimeSpan ShowReturned = TimeSpan.FromDays(30);

    public async Task<Payment> GetAsync(Guid id, Guid customerId)
    {
        var payment = await paymentRepository.FindAsync(id);
        if (payment == null || payment.CustomerId != customerId) throw new NotFoundException("Payment not found.");

        return payment;
    }

    public Task<Payment?> GetOpenAsync(Guid customerId) => paymentRepository.GetOpenAsync(customerId);

    public Task<List<Payment>> GetReturnedAsync(Guid customerId) =>
        paymentRepository.GetReturnedAsync(customerId, DateTimeOffset.UtcNow - ShowReturned);

    public Task<bool> HasOrderAsync(Guid id) => paymentRepository.HasOrderAsync(id);

    public async Task<Payment> CheckAsync(Guid id, Guid customerId)
    {
        await GetAsync(id, customerId);
        try
        {
            await SettleAsync(id, close: false);
        }
        catch (PaymentUnavailableException)
        {
            // The page says that the shop is still checking, and asks again.
        }

        return await GetAsync(id, customerId);
    }

    public async Task<Payment> StopAsync(Guid id, Guid customerId)
    {
        await GetAsync(id, customerId);
        try
        {
            await SettleAsync(id, close: true);
        }
        catch (PaymentUnavailableException)
        {
            throw new PaymentUnavailableException(
                "Payment is not available right now. Your basket stays as it is until we know whether you paid.");
        }

        return await GetAsync(id, customerId);
    }

    public Task HandleMessageAsync(Guid id) => SettleAsync(id, close: false);

    public Task SettleOverdueAsync(Guid id) => SettleAsync(id, close: true);

    public async Task ReturnMoneyAsync(Guid id)
    {
        var payment = await paymentRepository.FindAsync(id);
        if (payment is not { Status: PaymentStatus.Returning } || payment.NextTryOn > DateTimeOffset.UtcNow) return;

        try
        {
            await provider.RefundAsync(id);
        }
        catch
        {
            payment.TryReturnLater(DateTimeOffset.UtcNow);
            await paymentRepository.TrySaveAsync(payment);
            throw;
        }

        // If this is not saved, the provider is asked once more, and gives the money back only once.
        payment.ConfirmReturned();
        await paymentRepository.TrySaveAsync(payment);
    }

    public async Task RefundReturnAsync(Guid returnId)
    {
        if (await paymentRepository.FindReturnAsync(returnId) is not var (orderReturn, payment)) return;
        if (orderReturn.Status != ReturnStatus.Refunding || orderReturn.NextTryOn > DateTimeOffset.UtcNow) return;

        try
        {
            await provider.RefundPartAsync(payment.Id, orderReturn.Id, orderReturn.Amount!.Value);
        }
        catch
        {
            orderReturn.TryRefundLater(DateTimeOffset.UtcNow);
            await paymentRepository.TrySaveAsync(payment);
            throw;
        }

        // If this is not saved, the provider is asked once more, and knows the refund by its ID.
        orderReturn.ConfirmRefunded();
        await paymentRepository.TrySaveAsync(payment);
    }

    /// <summary>
    /// Asks the provider how the payment ended, and saves what follows from that at once. If another request was faster,
    /// it starts again with what that one has left.
    /// </summary>
    /// <param name="close">Nobody should be able to pay from now on.</param>
    private async Task SettleAsync(Guid id, bool close)
    {
        for (var tries = 1; ; tries++)
        {
            var payment = await paymentRepository.FindAsync(id);
            if (payment is not { Status: PaymentStatus.Open or PaymentStatus.NotPaid }) return;

            var answer = close ? await provider.CloseAsync(id) : await provider.GetAsync(id);

            switch (answer?.State)
            {
                case ProviderPaymentState.Paid when payment.Status == PaymentStatus.NotPaid:
                    payment.Refuse();
                    break;

                case ProviderPaymentState.Paid:
                    try
                    {
                        Complete(payment, answer.Amount);
                    }
                    catch (BusinessRuleException exception)
                    {
                        // Some of the order may already be there, so nothing of it may be saved.
                        paymentRepository.StartOver();
                        payment = await paymentRepository.FindAsync(id);
                        if (payment is not { Status: PaymentStatus.Open }) return;

                        logger.LogWarning("Payment {Id} is paid, but gives no order: {Reason}", id, exception.Message);
                        payment.Refuse();
                        UnlockBasket(payment);
                    }
                    break;

                // An unknown payment has no page to pay on. But until its time is over, the customer may still get one.
                case ProviderPaymentState.Closed when payment.Status == PaymentStatus.Open:
                case null when payment.Status == PaymentStatus.Open && close:
                    payment.EndUnpaid(isCertain: answer is not null);
                    UnlockBasket(payment);
                    break;

                // The time is over and the page is closed, so this answer is the last one.
                case ProviderPaymentState.Closed or null when close && payment.Status == PaymentStatus.NotPaid && payment.NextTryOn <= DateTimeOffset.UtcNow:
                    payment.ConfirmUnpaid();
                    break;

                default:
                    return;
            }

            // The last try throws the conflict instead.
            if (tries == MostTries) await paymentRepository.SaveAsync(payment);
            else if (!await paymentRepository.TrySaveAsync(payment)) continue;
            return;
        }
    }

    private void Complete(Payment payment, decimal paid)
    {
        if (paid != payment.Amount.Value) throw new BusinessRuleException("Another amount was paid.");
        var basket = basketRepository.GetById(payment.BasketId) ?? throw new BusinessRuleException("The basket is gone.");

        // Copies, because EF Core can't track one instance for two entities.
        purchaseService.Complete(basket, new Price(payment.Amount.Value), payment.Address!.Copy(), payment);
        payment.Complete();
    }

    /// <summary>Only for an open payment: a basket that is locked without one belongs to a later payment.</summary>
    private void UnlockBasket(Payment payment)
    {
        if (basketRepository.GetById(payment.BasketId) is { Status: BasketStatus.Paying } basket) basket.StopPaying();
    }
}
