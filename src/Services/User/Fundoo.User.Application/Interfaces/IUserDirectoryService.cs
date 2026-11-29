namespace Fundoo.User.Application.Interfaces;

public interface IUserDirectoryService
{
    Task<Guid?> FindUserIdByEmailAsync(
        string email,
        CancellationToken cancellationToken = default);
}