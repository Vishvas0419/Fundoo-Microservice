namespace Fundoo.Notes.Api.Contracts;
//This response model exposes a collaborator’s user ID in API responses without returning database-specific row details such as the note ID or timestamp
public sealed record CollaboratorResponse(Guid UserId);