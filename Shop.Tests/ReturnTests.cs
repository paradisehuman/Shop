using AwesomeAssertions;
using Shop.Domain.Entities;
using Shop.Domain.Enums;
using Shop.Domain.Events.Order;
using Shop.Domain.Exceptions;
using Shop.Domain.ValueObjects;

namespace Shop.Tests;

/// <summary>What customers can return, until when, and how much money they get for it.</summary>
public class ReturnTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;

    [Fact]
    public void AMugWithADiscount_Should_GiveWhatWasPaid()
    {
        var order = Shipped(paid: 95m, (20m, 2), (60m, 1));

        var mug = Register(order, (0, 1));

        order.AmountFor(mug).Should().Be(19m);
        Receive(order, mug);
        order.AmountFor(mug).Should().Be(19m);
        mug.Amount!.Value.Should().Be(19m);
        order.IsReturned.Should().BeFalse();
    }

    [Fact]
    public void Refunds_Should_AddUpToWhatWasPaid_ToTheCent()
    {
        var order = Shipped(paid: 1.00m, (0.35m, 3));

        new[] { 1, 2, 3 }.Select(_ => Arrive(order, (0, 1)).Amount!.Value).Should().Equal(0.33m, 0.34m, 0.33m);

        order.IsReturned.Should().BeTrue();
    }

    [Fact]
    public void AnySplit_Should_AddUpToWhatWasPaid()
    {
        var random = new Random(1);
        for (var i = 0; i < 500; i++)
        {
            var items = Enumerable.Range(0, random.Next(1, 5)).Select(_ => (Price: random.Next(1, 5001) / 100m, Quantity: random.Next(1, 6))).ToArray();
            var full = items.Sum(item => item.Price * item.Quantity);
            var paid = random.Next(2) == 0 ? full : Math.Round(full * 0.95m, 2, MidpointRounding.AwayFromZero);
            var order = Shipped(paid, items);
            var left = items.Select(item => item.Quantity).ToArray();

            var amounts = new List<decimal>();
            while (left.Sum() > 0)
            {
                var part = left.Select((quantity, index) => (Index: index, Quantity: random.Next(quantity + 1))).Where(p => p.Quantity > 0).ToArray();
                if (part.Length == 0) continue;
                foreach (var (index, quantity) in part) left[index] -= quantity;
                amounts.Add(Arrive(order, part).Amount!.Value);
            }

            amounts.Should().OnlyContain(amount => amount >= 0);
            amounts.Sum().Should().Be(paid);
            order.IsReturned.Should().BeTrue();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnOrderThatIsNotShipped_Should_NotBeReturned(bool isCancelled)
    {
        var order = NewOrder(95m, (100m, 1));
        if (isCancelled) order.Cancel();

        order.ReturnableUntil.Should().BeNull();
        ExpectRefused(() => Register(order, (0, 1)), "Only a shipped order can be returned.");
        order.Returns.Should().BeEmpty();
    }

    [Fact]
    public void TheLastMoment_Should_Count()
    {
        var order = Shipped(paid: 95m, (100m, 2));
        var end = order.ShippedAt!.Value + TimeSpan.FromDays(30);

        order.ReturnableUntil.Should().Be(end);
        Register(order, end, (0, 1));
        ExpectRefused(() => Register(order, end.AddTicks(1), (0, 1)), "The 30 days for returning this order are over.");
        order.Returns.Should().ContainSingle();
    }

    [Fact]
    public void AParcel_Should_ArriveAfterThe30Days()
    {
        var order = Shipped(paid: 95m, (100m, 1));
        var parcel = Register(order, (0, 1));
        var later = Now.AddDays(45);

        order.ReceiveReturn(parcel.Id, EverythingOf(parcel), later);

        parcel.ArrivedAt.Should().Be(later);
    }

    [Theory]
    [InlineData("2")]
    [InlineData("1 1")] // the same product twice
    [InlineData("2147483647 2147483647")] // too much for an int
    public void MoreThanWasBought_Should_BeRefused(string quantities)
    {
        var order = Shipped(paid: 40m, (20m, 2));
        Register(order, (0, 1));

        ExpectRefused(() => Register(order, quantities.Split(' ').Select(q => (0, int.Parse(q))).ToArray()),
            "Only 1 × Product 0 can still be returned.");

        order.Returns.Should().ContainSingle();
    }

    [Theory]
    [InlineData("")]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("2 -1")] // together they would be 1
    public void NothingChosen_Should_BeRefused(string quantities)
    {
        var order = Shipped(paid: 40m, (20m, 2));
        var items = quantities.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(q => (0, int.Parse(q))).ToArray();

        ExpectRefused(() => Register(order, items), "Choose at least one item to return.");
    }

    [Fact]
    public void AnotherProduct_Should_BeRefused()
    {
        var order = Shipped(paid: 20m, (20m, 1));

        ExpectRefused(() => order.RegisterReturn([(Guid.NewGuid(), 1)], Now), "This product is not part of the order.");
    }

    [Fact]
    public void WithdrawnAndClosedItems_Should_BeReturnableAgain()
    {
        var order = Shipped(paid: 20m, (20m, 1));

        order.WithdrawReturn(Register(order, (0, 1)).Id);
        order.CloseReturn(Register(order, (0, 1)).Id, Now);
        Arrive(order, (0, 1)).Amount!.Value.Should().Be(20m);

        order.Returns.Select(r => r.Status).Should().Equal(ReturnStatus.Withdrawn, ReturnStatus.Closed, ReturnStatus.Refunding);
        ExpectRefused(() => Register(order, (0, 1)), "Only 0 × Product 0 can still be returned.");
    }

    [Fact]
    public void AReturnThatTheShopClosed_Should_LeaveTimeForAnotherOne()
    {
        // Two mugs were registered on the last day, and later only one was in the parcel.
        var order = Shipped(paid: 40m, (20m, 2));
        var parcel = Register(order, order.ReturnableUntil!.Value, (0, 2));
        var closed = Now.AddDays(33);
        ExpectRefused(() => Register(order, closed, (0, 1)), "The 30 days for returning this order are over.");

        order.CloseReturn(parcel.Id, closed);

        order.ReturnableUntil.Should().Be(closed.AddDays(14));
        Register(order, closed.AddDays(14), (0, 1)).Status.Should().Be(ReturnStatus.Expected);
        ExpectRefused(() => Register(order, closed.AddDays(14).AddTicks(1), (0, 1)), "The 30 days for returning this order are over.");
    }

    [Fact]
    public void AReturnThatIsClosedEarly_Should_NotShortenTheTime()
    {
        var order = Shipped(paid: 20m, (20m, 1));

        order.CloseReturn(Register(order, (0, 1)).Id, Now);

        order.ReturnableUntil.Should().Be(order.ShippedAt!.Value.AddDays(30));
    }

    [Fact]
    public void AWithdrawnReturn_Should_NotGiveMoreTime()
    {
        var order = Shipped(paid: 20m, (20m, 1));

        order.WithdrawReturn(Register(order, (0, 1)).Id);

        order.ReturnableUntil.Should().Be(order.ShippedAt!.Value.AddDays(30));
    }

    [Theory]
    [InlineData("withdraw")]
    [InlineData("close")]
    [InlineData("receive")]
    public void AReturn_Should_EndOnce(string first)
    {
        var order = Shipped(paid: 20m, (20m, 1));
        var parcel = Register(order, (0, 1));
        var steps = new Dictionary<string, Action>
        {
            ["withdraw"] = () => order.WithdrawReturn(parcel.Id),
            ["close"] = () => order.CloseReturn(parcel.Id, Now),
            ["receive"] = () => Receive(order, parcel)
        };
        steps[first]();
        var status = parcel.Status;

        foreach (var step in steps.Values) ExpectRefused(step, "This return is no longer expected.");

        parcel.Status.Should().Be(status);
    }

    [Fact]
    public void AnUnknownReturn_Should_NotBeFound()
    {
        var order = Shipped(paid: 20m, (20m, 1));
        var id = Guid.NewGuid();

        foreach (var step in new Action[]
                 {
                     () => order.WithdrawReturn(id), () => order.CloseReturn(id, Now),
                     () => order.ReceiveReturn(id, new Dictionary<Guid, int>(), Now)
                 })
        {
            step.Should().Throw<NotFoundException>().WithMessage("Return not found.");
        }
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(-1, false)]
    [InlineData(1, true)]
    public void MoreSellableThanReturned_Should_BeRefused(int quantity, bool isAnotherProduct)
    {
        var order = Shipped(paid: 40m, (20m, 2));
        var parcel = Register(order, (0, 1));
        var sellable = new Dictionary<Guid, int> { [isAnotherProduct ? Guid.NewGuid() : order.Items[0].ProductId] = quantity };

        ExpectRefused(() => order.ReceiveReturn(parcel.Id, sellable, Now), "Check how many items can be sold again.");

        parcel.Status.Should().Be(ReturnStatus.Expected);
        parcel.ArrivedAt.Should().BeNull();
    }

    [Fact]
    public void AReturnWithAPayment_Should_StartItsRefund()
    {
        var order = Shipped(paid: 20m, (20m, 1));

        var parcel = Arrive(order, (0, 1));

        parcel.Should().BeEquivalentTo(new { Status = ReturnStatus.Refunding, ArrivedAt = Now, NextTryOn = Now });
        order.Payment!.Status.Should().Be(PaymentStatus.Completed);
        parcel.ConfirmRefunded();
        parcel.Should().BeEquivalentTo(new { Status = ReturnStatus.Refunded, NextTryOn = (DateTimeOffset?)null });
    }

    [Fact]
    public void WithoutAPayment_Should_BeFinishedOnArrival()
    {
        var order = NewOrder(paid: 95m, hasPayment: false, (100m, 1));
        order.Ship();

        var parcel = Arrive(order, (0, 1));

        parcel.Should().BeEquivalentTo(new { Status = ReturnStatus.Arrived, NextTryOn = (DateTimeOffset?)null });
        parcel.Amount!.Value.Should().Be(95m); // for the total of all discounts
    }

    [Fact]
    public void AFreeItemInAPaidOrder_Should_BeFinishedOnArrival()
    {
        // The provider refuses a refund of nothing, so the shop would ask for ever.
        var order = Shipped(paid: 20m, (20m, 1), (0m, 1));

        var parcel = Arrive(order, (1, 1));

        parcel.Should().BeEquivalentTo(new { Status = ReturnStatus.Arrived, NextTryOn = (DateTimeOffset?)null });
        parcel.Amount!.Value.Should().Be(0m);
    }

    [Fact]
    public void AFreeOrder_Should_BeReturnable()
    {
        var order = NewOrder(paid: 0m, hasPayment: false, (0m, 2));
        order.Ship();

        Arrive(order, (0, 2)).Status.Should().Be(ReturnStatus.Arrived);
    }

    [Fact]
    public void RegisteringAndReceiving_Should_RaiseEvents()
    {
        var order = Shipped(paid: 60m, (20m, 3));
        order.ClearDomainEvents();

        var parcel = Register(order, (0, 1));
        order.WithdrawReturn(Register(order, (0, 1)).Id);
        order.CloseReturn(Register(order, (0, 1)).Id, Now);
        order.DomainEvents.Should().HaveCount(3).And.AllBeOfType<ReturnRegisteredEvent>();
        order.DomainEvents.OfType<ReturnRegisteredEvent>().First().ReturnId.Should().Be(parcel.Id).And.NotBeEmpty();

        order.ClearDomainEvents();
        Receive(order, parcel);
        order.DomainEvents.Should().ContainSingle().Which.Should().BeOfType<ReturnArrivedEvent>().Which.ReturnId.Should().Be(parcel.Id);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(10, 10)]
    [InlineData(600, 60)]
    public void ARefundThatFails_Should_WaitAsLongAsItHasWaited_WithinLimits(int minutesSoFar, int minutesToWait)
    {
        var parcel = Arrive(Shipped(paid: 20m, (20m, 1)), (0, 1));
        var now = Now.AddMinutes(minutesSoFar);

        parcel.TryRefundLater(now);

        parcel.NextTryOn.Should().Be(now.AddMinutes(minutesToWait));
        parcel.Status.Should().Be(ReturnStatus.Refunding);
    }

    [Fact]
    public void ARefundThatDoesNotFitTheStatus_Should_BeAMistakeInTheCode()
    {
        var parcel = Register(Shipped(paid: 20m, (20m, 1)), (0, 1));

        parcel.Invoking(p => p.ConfirmRefunded()).Should().Throw<InvalidOperationException>();
        parcel.Invoking(p => p.TryRefundLater(Now)).Should().Throw<InvalidOperationException>();
    }

    private static Order Shipped(decimal paid, params (decimal Price, int Quantity)[] items)
    {
        var order = NewOrder(paid, items);
        order.Ship();
        return order;
    }

    private static Order NewOrder(decimal paid, params (decimal Price, int Quantity)[] items) => NewOrder(paid, hasPayment: true, items);

    private static Order NewOrder(decimal paid, bool hasPayment, params (decimal Price, int Quantity)[] items)
    {
        var basket = new Basket(Guid.NewGuid());
        for (var i = 0; i < items.Length; i++)
        {
            basket.AddItem(new Product(Guid.NewGuid(), "picture", $"Product {i}", "Description", new Price(items[i].Price), new Stock(100)),
                items[i].Quantity).Reserve();
        }

        var payment = hasPayment ? new Payment(basket.CustomerId, basket.Id, new Price(paid), TestAddress.Home, Now) : null;
        payment?.Complete();
        return new Order(basket.CustomerId, basket.Items, new Price(paid), TestAddress.Home, payment: payment);
    }

    /// <summary>The items are the numbers of the products in the order, with their quantities.</summary>
    private static OrderReturn Register(Order order, params (int Item, int Quantity)[] items) => Register(order, Now, items);

    private static OrderReturn Register(Order order, DateTimeOffset now, params (int Item, int Quantity)[] items) =>
        order.RegisterReturn(items.Select(i => (order.Items[i.Item].ProductId, i.Quantity)), now);

    private static OrderReturn Arrive(Order order, params (int Item, int Quantity)[] items) => Receive(order, Register(order, items));

    private static OrderReturn Receive(Order order, OrderReturn parcel) => order.ReceiveReturn(parcel.Id, EverythingOf(parcel), Now);

    private static Dictionary<Guid, int> EverythingOf(OrderReturn parcel) => parcel.Items.ToDictionary(i => i.ProductId, i => i.Quantity);

    private static void ExpectRefused(Action act, string message) => act.Should().Throw<BusinessRuleException>().WithMessage(message);
}
