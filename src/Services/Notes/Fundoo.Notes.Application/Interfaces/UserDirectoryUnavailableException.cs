namespace Fundoo.Notes.Application.Interfaces;

public sealed class UserDirectoryUnavailableException : Exception
{
    public UserDirectoryUnavailableException(
        string message,
        Exception innerException)
        : base(message, innerException)
    {
    }
}