namespace YardLedger.Application.Exceptions;

public sealed class ResourceConflictException() : Exception("The request conflicts with the current resource state.");
