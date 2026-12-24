namespace Shop.Domain.Exceptions;

public class NotFoundException(string message) : Exception(message);
