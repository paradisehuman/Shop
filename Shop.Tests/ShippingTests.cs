using AwesomeAssertions;
using Shop.Domain.Entities;
using Shop.Domain.Events.Order;
using Shop.Domain.Exceptions;
using Shop.Domain.ValueObjects;

namespace Shop.Tests;

public static class TestAddress
{
    public static Address Home => new("Sara Miller", "12 Lake Road", "K1A 0B1", "Ottawa", "Canada");
}

public class ShippingTests
{
    [Fact]
    public void AnAddress_Should_BeStoredWithoutSpacesAround()
    {
        var address = new Address(" Sara Miller", "12 Lake Road ", " K1A 0B1 ", "Ottawa", "Canada\n");

        address.Should().BeEquivalentTo(TestAddress.Home);
    }

    [Theory]
    [InlineData(0, "Enter a name.")]
    [InlineData(1, "Enter a street.")]
    [InlineData(2, "Enter a postal code.")]
    [InlineData(3, "Enter a city.")]
    [InlineData(4, "Enter a country.")]
    public void AnAddress_Should_NeedEveryPart(int missing, string message)
    {
        var parts = new[] { "Sara Miller", "12 Lake Road", "K1A 0B1", "Ottawa", "Canada" };
        parts[missing] = "  ";
        var act = () => new Address(parts[0], parts[1], parts[2], parts[3], parts[4]);

        act.Should().Throw<BusinessRuleException>().WithMessage(message);
    }

    [Fact]
    public void AnAddress_Should_FitIntoTheDatabase()
    {
        var act = (int length) => new Address("Sara Miller", new string('a', length), "K1A 0B1", "Ottawa", "Canada");

        act.Invoking(a => a(200)).Should().NotThrow();
        act.Invoking(a => a(201)).Should().Throw<BusinessRuleException>()
            .WithMessage("The street cannot be longer than 200 characters.");
    }

    [Fact]
    public void AnOrder_Should_BeShippedOnce()
    {
        var order = new Order(Guid.NewGuid(), [], new Price(0), TestAddress.Home);
        order.ShippedAt.Should().BeNull();
        order.ClearDomainEvents();

        order.Ship();

        order.ShippedAt.Should().BeCloseTo(DateTimeOffset.UtcNow, TimeSpan.FromSeconds(5));
        order.DomainEvents.Should().ContainSingle().Which.Should().BeOfType<OrderShippedEvent>()
            .Which.OrderId.Should().Be(order.Id);
        order.Invoking(o => o.Ship()).Should().Throw<BusinessRuleException>().WithMessage("This order is already shipped.");
        order.DomainEvents.Should().ContainSingle();
    }
}
