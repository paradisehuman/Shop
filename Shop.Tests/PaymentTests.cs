using AwesomeAssertions;
using Shop.Domain.Entities;
using Shop.Domain.Enums;
using Shop.Domain.Events.Basket;
using Shop.Domain.Events.Payment;
using Shop.Domain.Exceptions;
using Shop.Domain.ValueObjects;

namespace Shop.Tests;

/// <summary>What a payment and a basket that is being paid allow, without a database.</summary>
public class PaymentTests
{
    private const string Locked = "You're paying for this basket. Finish or stop paying before you change it.";

    [Fact]
    public void ANewPayment_Should_BeOpen()
    {
        var payment = NewPayment();

        payment.Id.Should().NotBeEmpty();
        payment.Status.Should().Be(PaymentStatus.Open);
        payment.Address.Should().BeEquivalentTo(TestAddress.Home);
    }

    [Theory]
    [InlineData("complete", PaymentStatus.Completed)]
    [InlineData("end", PaymentStatus.NotPaid)]
    [InlineData("refuse", PaymentStatus.Returning)]
    [InlineData("end refuse", PaymentStatus.Returning)] // paid after the shop gave it up
    [InlineData("refuse returned", PaymentStatus.Returned)]
    [InlineData("complete cancel", PaymentStatus.Returning)]
    [InlineData("complete cancel returned", PaymentStatus.Returned)]
    public void AllowedSteps_Should_LeadToTheNextStatus(string steps, PaymentStatus expected)
    {
        var payment = NewPayment();

        foreach (var step in steps.Split(' ')) Do(payment, step);

        payment.Status.Should().Be(expected);
    }

    [Theory]
    [InlineData("", "returned")]
    [InlineData("", "cancel")]
    [InlineData("end", "cancel")]
    [InlineData("refuse", "cancel")]
    [InlineData("complete cancel", "cancel")]
    [InlineData("complete cancel", "complete")]
    [InlineData("complete", "complete")]
    [InlineData("complete", "end")]
    [InlineData("complete", "refuse")] // the order exists
    [InlineData("complete", "address")]
    [InlineData("end", "complete")]
    [InlineData("end", "end")]
    [InlineData("end", "address")]
    [InlineData("end", "returned")]
    [InlineData("refuse", "complete")]
    [InlineData("refuse", "end")]
    [InlineData("refuse", "refuse")]
    [InlineData("refuse returned", "returned")]
    [InlineData("refuse returned", "refuse")]
    public void OtherSteps_Should_BeRefused(string before, string step)
    {
        var payment = NewPayment();
        foreach (var earlier in before.Split(' ', StringSplitOptions.RemoveEmptyEntries)) Do(payment, earlier);
        var status = payment.Status;

        payment.Invoking(p => Do(p, step)).Should().Throw<InvalidOperationException>();

        payment.Status.Should().Be(status);
    }

    [Fact]
    public void TheAddress_Should_StayOnlyWhileItIsNeeded()
    {
        var (completed, refused, unpaid) = (NewPayment(), NewPayment(), NewPayment());
        completed.Complete();
        refused.Refuse();
        unpaid.EndUnpaid(isCertain: true);

        completed.Address.Should().BeNull(); // the order has its own
        refused.Address.Should().BeNull();
        unpaid.Address.Should().NotBeNull(); // for the checkout form
    }

    [Fact]
    public void TheAddress_Should_ChangeWhileThePaymentIsOpen()
    {
        var payment = NewPayment();

        payment.ChangeAddress(new Address("Omar", "1 Hill Street", "K2B 1C2", "Ottawa", "Canada"));

        payment.Address!.Name.Should().Be("Omar");
    }

    [Fact]
    public void Refusing_Should_TellTheCustomer_AndReturnTheMoneyAtOnce()
    {
        var payment = NewPayment();
        payment.Refuse();

        payment.DomainEvents.Should().ContainSingle().Which.Should().BeOfType<PaymentRefusedEvent>()
            .Which.PaymentId.Should().Be(payment.Id);
        payment.ReturningSince.Should().BeCloseTo(DateTimeOffset.UtcNow, TimeSpan.FromSeconds(5));
        payment.NextTryOn.Should().Be(payment.ReturningSince);
    }

    /// <summary>The customer gets the email about the cancelled order, and not the one about an order that couldn't be created.</summary>
    [Fact]
    public void ACancelledOrder_Should_ReturnTheMoneyAtOnce_WithoutAnEventOfItsOwn()
    {
        var payment = NewPayment();
        payment.Complete();

        payment.ReturnForCancelledOrder();

        payment.ReturningSince.Should().BeCloseTo(DateTimeOffset.UtcNow, TimeSpan.FromSeconds(5));
        payment.NextTryOn.Should().Be(payment.ReturningSince);
        payment.DomainEvents.Should().BeEmpty();
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(10, 10)]
    [InlineData(600, 60)]
    public void ReturningAgain_Should_WaitLongerEachTime(int minutesSoFar, int minutesToWait)
    {
        var payment = NewPayment();
        payment.Refuse();
        var now = payment.ReturningSince!.Value.AddMinutes(minutesSoFar);

        payment.TryReturnLater(now);

        payment.NextTryOn.Should().Be(now.AddMinutes(minutesToWait));
    }

    [Fact]
    public void ABasketThatIsBeingPaid_Should_NotChange()
    {
        var product = NewProduct();
        var basket = new Basket(Guid.NewGuid());
        basket.AddItem(product, 2).Reserve();
        basket.StartPaying(null);

        foreach (var change in new Action<Basket>[]
                 {
                     b => b.AddItem(product, 1), b => b.ChangeQuantity(product.Id, 1), b => b.RemoveItem(product.Id),
                     b => b.ReleaseItems(), b => b.StartPaying(null)
                 })
        {
            basket.Invoking(change).Should().Throw<BusinessRuleException>().WithMessage(Locked);
        }

        basket.Items.Should().ContainSingle().Which.Should().BeEquivalentTo(new { Quantity = 2, IsReserved = true });
        product.Stock.Quantity.Should().Be(3);
    }

    [Fact]
    public void StoppingToPay_Should_UnlockTheBasket_WithItsFullPriceAndOldAge()
    {
        var basket = new Basket(Guid.NewGuid());
        basket.AddItem(NewProduct(), 2).Reserve();
        var discount = new Discount(0.05m, "5% off", basket.CustomerId);
        var before = DateTimeOffset.UtcNow;
        basket.StartPaying(discount);
        var started = basket.LastChangedAt;
        basket.TotalPrice.Value.Should().Be(19m);

        basket.StopPaying();

        basket.Status.Should().Be(BasketStatus.Active);
        basket.TotalPrice.Value.Should().Be(20m);
        discount.Status.Should().Be(DiscountStatus.Active);
        started.Should().BeOnOrAfter(before);
        basket.LastChangedAt.Should().Be(started); // or someone could hold the stock for ever
    }

    [Fact]
    public void OnlyABasketThatIsBeingPaid_Should_BeCompletedOrStopped()
    {
        var basket = new Basket(Guid.NewGuid());
        basket.AddItem(NewProduct(), 1).Reserve();

        basket.Invoking(b => b.CompletePurchase()).Should().Throw<BusinessRuleException>();
        basket.Invoking(b => b.StopPaying()).Should().Throw<BusinessRuleException>();
        basket.Status.Should().Be(BasketStatus.Active);
    }

    [Fact]
    public void ADiscount_Should_BeReportedWhenItIsUsed_NotWhenPayingStarts()
    {
        var basket = new Basket(Guid.NewGuid());
        basket.AddItem(NewProduct(), 1).Reserve();
        basket.ClearDomainEvents();

        basket.StartPaying(new Discount(0.05m, "5% off", basket.CustomerId));
        basket.DomainEvents.Should().BeEmpty();
        basket.CompletePurchase();

        basket.DomainEvents.Select(e => e.GetType()).Should().Equal(typeof(DiscountAppliedEvent), typeof(BasketCompletedEvent));
    }

    [Fact]
    public void ACopiedAddress_Should_BeAnotherObjectWithTheSameParts()
    {
        var copy = TestAddress.Home.Copy();

        copy.Should().BeEquivalentTo(TestAddress.Home);
    }

    private static void Do(Payment payment, string step)
    {
        switch (step)
        {
            case "complete": payment.Complete(); break;
            case "end": payment.EndUnpaid(isCertain: true); break;
            case "refuse": payment.Refuse(); break;
            case "cancel": payment.ReturnForCancelledOrder(); break;
            case "returned": payment.ConfirmReturned(); break;
            default: payment.ChangeAddress(TestAddress.Home); break;
        }
    }

    private static Payment NewPayment() =>
        new(Guid.NewGuid(), Guid.NewGuid(), new Price(95m), TestAddress.Home, DateTimeOffset.UtcNow.AddMinutes(15));

    private static Product NewProduct() => new(Guid.NewGuid(), "picture", "Product", "Description", new Price(10m), new Stock(5));
}
