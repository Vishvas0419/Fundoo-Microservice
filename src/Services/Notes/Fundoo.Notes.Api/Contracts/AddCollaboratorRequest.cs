using System.ComponentModel.DataAnnotations;

namespace Fundoo.Notes.Api.Contracts;
//This request model defines the JSON body for adding a collaborator and validates that the supplied email is present and well-formed.
public sealed record AddCollaboratorRequest(
    [param: Required]
    [param: EmailAddress]
    string Email);