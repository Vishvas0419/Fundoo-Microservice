namespace Fundoo.Notes.Application.Services;
//Carries the add outcome and, on success, the collaborator’s user ID from the service to the API.
public sealed record CollaboratorAddResult(
    CollaboratorAddStatus Status,
    Guid? CollaboratorUserId = null);