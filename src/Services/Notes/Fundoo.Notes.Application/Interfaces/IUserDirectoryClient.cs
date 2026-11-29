namespace Fundoo.Notes.Application.Interfaces;

public interface IUserDirectoryClient
{
    Task<Guid?> FindUserIdByEmailAsync(
        string email,
        CancellationToken cancellationToken = default);
}