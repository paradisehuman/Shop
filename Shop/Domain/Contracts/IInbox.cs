namespace Shop.Domain.Contracts;

public interface IInbox
{
    /// <summary>Runs the handler unless this consumer has already handled the event.</summary>
    Task HandleOnceAsync(Guid eventId, string consumer, Func<Task> handler);
}
