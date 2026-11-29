using Fundoo.Notes.Application.Interfaces;
using Fundoo.Notes.Domain.Entities;
using Microsoft.Extensions.Logging;
using System.Data.Common;

namespace Fundoo.Notes.Application.Services;

public class NoteService : INoteService
{
    private readonly INoteRepository _noteRepository;
    private readonly INoteCache _noteCache;
    private readonly ILogger<NoteService> _logger;
    private readonly IUserDirectoryClient _userDirectoryClient;

    public NoteService(
        INoteRepository noteRepository,
        INoteCache noteCache,
        IUserDirectoryClient userDirectoryClient,
        ILogger<NoteService> logger)
    {
        _noteRepository = noteRepository;
        _noteCache = noteCache;
        _userDirectoryClient = userDirectoryClient;
        _logger = logger;
    }

    public Task<IReadOnlyList<Note>> GetByCategoryAsync(
    Guid userId,
    string category,
    CancellationToken cancellationToken = default)
    {
        return _noteRepository.GetByCategoryAsync(
            userId, category, cancellationToken);
    }

    public Task<IReadOnlyList<Note>> GetAllAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        return _noteRepository.GetAllAsync(
            userId, cancellationToken);
    }

    //public Task<Note?> GetByIdAsync(
    //    Guid noteId,
    //    Guid userId,
    //    CancellationToken cancellationToken = default)
    //{
    //    return _noteRepository.GetByIdAsync(
    //        noteId, userId, cancellationToken);
    //}
    public async Task<Note?> GetByIdAsync(
    Guid noteId,
    Guid userId,
    CancellationToken cancellationToken = default)
    {
        var cachedNote = await _noteCache.GetAsync(
            userId,
            noteId,
            cancellationToken);
        //cache hit
        if (cachedNote is not null)
        {
            _logger.LogDebug("Note cache hit");
            return cachedNote;
        }
        _logger.LogDebug("Note cache miss");
        //cache miss will go to PG db
        var note = await _noteRepository.GetByIdAsync(
            noteId,
            userId,
            cancellationToken);

        //if cache miss add to redis cache DB first, then return the note
        if (note is not null)
        {
            await _noteCache.SetAsync(note, cancellationToken);
        }

        return note;
    }

    public async Task<Note> CreateAsync(
        Guid userId,
        string title,
        string content,
        string? color,
        CancellationToken cancellationToken = default)
    {
        if (userId == Guid.Empty)
        {
            throw new ArgumentException("User ID is required.");
        }

        if (string.IsNullOrWhiteSpace(title))
        {
            throw new ArgumentException("Title is required.");
        }

        var now = DateTime.UtcNow;

        var note = new Note
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Title = title.Trim(),
            Content = content ?? "",
            Color = string.IsNullOrWhiteSpace(color)
                ? null
                : color.Trim(),
            IsPinned = false,
            IsArchived = false,
            IsTrashed = false,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };

        await _noteRepository.AddAsync(note, cancellationToken);

        _logger.LogInformation("Note created");

        return note;
    }

    public async Task<bool> UpdateAsync(
    Guid noteId,
    Guid userId,
    string title,
    string content,
    string? color,
    CancellationToken cancellationToken = default)
    {
        var note = await _noteRepository.GetByIdAsync(
            noteId,
            userId,
            cancellationToken);

        if (note is null)
        {
            _logger.LogDebug("Note update skipped because the note was not found");
            return false;
        }

        note.Title = title.Trim();
        note.Content = content ?? "";
        note.Color = string.IsNullOrWhiteSpace(color)
            ? null
            : color.Trim();
        note.UpdatedAtUtc = DateTime.UtcNow;

        //pg updation 
        var updated = await _noteRepository.UpdateAsync(
        note,
        userId,
        cancellationToken);

        if (updated)
        {
            await _noteCache.RemoveAsync(userId, noteId, cancellationToken); //cache invalidation

            if (note.UserId != userId)
            {
                await _noteCache.RemoveAsync(
                    note.UserId,
                    noteId,
                    cancellationToken);
            }

            _logger.LogInformation("Note updated");
        }

        return updated;
    }

    public async Task<bool> DeleteAsync(
        Guid noteId,
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        var deleted = await _noteRepository.DeleteAsync(
            noteId, userId, cancellationToken);
        if(deleted)
        {
            await _noteCache.RemoveAsync(userId, noteId, cancellationToken);
            _logger.LogInformation("Note deleted");
        }
        return deleted;
    }

    public async Task<bool> SetPinnedAsync(
    Guid noteId,
    Guid userId,
    bool isPinned,
    CancellationToken cancellationToken = default)
    {
         var updated = await _noteRepository.SetPinnedAsync(
            noteId, userId, isPinned, cancellationToken);

        if(updated)
        {
            await _noteCache.RemoveAsync(userId, noteId, cancellationToken);
            _logger.LogInformation("Note pin state changed to {IsPinned}", isPinned);
        }
        return updated;
    }
    public async Task<bool> SetArchivedAsync(
    Guid noteId,
    Guid userId,
    bool isArchived,
    CancellationToken cancellationToken = default)
    {
        var archived =  await _noteRepository.SetArchivedAsync(
            noteId, userId, isArchived, cancellationToken);

        if(archived)
        {
            await _noteCache.RemoveAsync(userId, noteId, cancellationToken);
            _logger.LogInformation("Note archive state changed to {IsArchived}", isArchived);
        }
        return archived;
    }

    public async Task<bool> SetTrashedAsync(
    Guid noteId,
    Guid userId,
    bool isTrashed,
    CancellationToken cancellationToken = default)
    {
        var trashed = await _noteRepository.SetTrashedAsync(
            noteId, userId, isTrashed, cancellationToken);

        if(trashed)
        {
            await _noteCache.RemoveAsync(userId, noteId, cancellationToken);
            _logger.LogInformation("Note trash state changed to {IsTrashed}", isTrashed);
        }
        return trashed;
    }

    //collaborator bussiness logic
    public async Task<CollaboratorAddResult> AddCollaboratorAsync(
    Guid ownerUserId,
    Guid noteId,
    string collaboratorEmail,
    CancellationToken cancellationToken = default)
    {
        // Check ownership first, so we don't query the User service
        // for a note the caller does not own.
        var note = await _noteRepository.GetByIdAsync(
            noteId,
            ownerUserId,
            cancellationToken);

        if (note is null)
        {
            return new CollaboratorAddResult(
                CollaboratorAddStatus.NoteNotFound);
        }

        var collaboratorUserId =
            await _userDirectoryClient.FindUserIdByEmailAsync(
                collaboratorEmail,
                cancellationToken);

        if (collaboratorUserId is null)
        {
            return new CollaboratorAddResult(
                CollaboratorAddStatus.UserNotFound);
        }

        if (collaboratorUserId.Value == ownerUserId)
        {
            return new CollaboratorAddResult(
                CollaboratorAddStatus.CannotAddSelf);
        }



        //the note service checks ownership through the repository, looks up the email through IUserDirectoryClient, then asks the repository to add or remove the collaborator.
        //It verifies note ownership, resolves the email to a registered Fundoo user, prevents adding the owner as their own collaborator, and delegates persistence to the repository.

        //Adds a user to a note only when the caller owns it; reports whether it was added, already present, or the note wasn’t found.
        var status = await _noteRepository.AddCollaboratorAsync(
            noteId,
            ownerUserId,
            collaboratorUserId.Value,
            cancellationToken);

        return new CollaboratorAddResult(status, collaboratorUserId.Value);
    }

    //Returns the collaborator IDs for a note owned by the caller; returns null if the caller doesn’t own or the note doesn’t exist.
    public Task<IReadOnlyList<Guid>?> GetCollaboratorsAsync(
        Guid ownerUserId,
        Guid noteId,
        CancellationToken cancellationToken = default)
    {
        return _noteRepository.GetCollaboratorsAsync(
            ownerUserId,
            noteId,
            cancellationToken);
    }

    //Removes a collaborator from a note only when the caller owns it.
    public Task<bool> RemoveCollaboratorAsync(
        Guid ownerUserId,
        Guid noteId,
        Guid collaboratorUserId,
        CancellationToken cancellationToken = default)
    {
        return _noteRepository.RemoveCollaboratorAsync(
            ownerUserId,
            noteId,
            collaboratorUserId,
            cancellationToken);
    }

}
