namespace Fundoo.Notes.Application.Services;
//Defines the possible outcomes when adding someone to a note. The API uses these outcomes to choose the right HTTP response.
public enum CollaboratorAddStatus
{
    Added,
    NoteNotFound,
    UserNotFound,
    CannotAddSelf,
    AlreadyCollaborator
}