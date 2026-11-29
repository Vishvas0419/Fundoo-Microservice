using System.ComponentModel.DataAnnotations;

namespace Fundoo.User.Api.Contracts.Internal;

public sealed record UserLookupRequest(
    [param: Required]
    [param: EmailAddress]
    string Email);