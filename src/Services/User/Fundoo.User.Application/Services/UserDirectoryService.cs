using Fundoo.User.Application.Interfaces;

namespace Fundoo.User.Application.Services;

public sealed class UserDirectoryService : IUserDirectoryService
{
    private readonly IUserRepository _userRepository;

    public UserDirectoryService(IUserRepository userRepository)
    {
        _userRepository = userRepository;
    }

    //Resolves an email to the ID of an active Fundoo user, reusing the repository’s existing normalized-email lookup. Inactive accounts and unknown emails both return null
    public async Task<Guid?> FindUserIdByEmailAsync(
        string email,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            return null;
        }

        var normalizedEmail = email.Trim().ToUpperInvariant();

        var user = await _userRepository.GetByNormalizedEmailAsync(
            normalizedEmail,
            cancellationToken);

        if (user is null || !user.IsActive)
        {
            return null;
        }

        return user.Id;
    }
}