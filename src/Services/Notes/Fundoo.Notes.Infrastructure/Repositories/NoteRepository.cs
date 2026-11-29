using Fundoo.Notes.Application.Interfaces;
using Fundoo.Notes.Application.Services;
using Fundoo.Notes.Domain.Entities;
using Fundoo.Notes.Infrastructure.Database;
using Npgsql;
using System.Reflection.Metadata;
//using NpgsqlTypes;

namespace Fundoo.Notes.Infrastructure.Repositories;

public class NoteRepository : INoteRepository
{
    private readonly IDbConnectionFactory _connectionFactory;

    public NoteRepository(IDbConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    //Returns the caller’s own notes and notes shared with them, while keeping trashed notes visible only to their owner.
    public async Task<IReadOnlyList<Note>> GetAllAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT id, user_id, title, content, color,
                   is_pinned, is_archived, is_trashed,
                   created_at_utc, updated_at_utc
            FROM notes n
            WHERE n.user_id = @userId
            OR (
                EXISTS (
                    SELECT 1
                    FROM note_collaborators nc
                    WHERE nc.note_id = n.id
                      AND nc.collaborator_user_id = @userId
                )
                AND n.is_trashed = FALSE
            )
            ORDER BY updated_at_utc DESC;
            """;

        var notes = new List<Note>(); //a collection to store all the records returned from PostgreSQL.

        await using var connection = _connectionFactory.CreateConnection(); //This creates a connection object and opens a connection to PostgreSQL.

        await connection.OpenAsync(cancellationToken);//opens the connection so that we can communicate between asp.net and postgres DB but first it checks connection pool for existing connection pool, if not present then creates a new one.

        await using var command = new NpgsqlCommand(sql, connection); //executes SQL queries written above for a specific DB - Postgres (acc to conn string)
        command.Parameters.AddWithValue("userId", userId);//passes values safely above in the sql query i.e @userId, PostgreSQL receives the query and parameter value separately. This protects against SQL injection through parameter values.

        await using var reader = await command.ExecuteReaderAsync(cancellationToken); //when we execute the SELECT query it reads database records and store it in a NpgsqlReader

        //ReadAsync() moves the reader to the next row.
        while (await reader.ReadAsync(cancellationToken))
        {
            notes.Add(MapNote(reader)); //Each row is converted into a Note object using MapNote().
        }

        return notes;
    }

    //Allow a collaborator to retrieve a shared note by ID, while hiding trashed notes and notes they don’t own or have access to.
    public async Task<Note?> GetByIdAsync(
        Guid noteId,
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT id, user_id, title, content, color,
                   is_pinned, is_archived, is_trashed,
                   created_at_utc, updated_at_utc
            FROM notes
            WHERE id = @noteId
            AND is_trashed = FALSE
            AND (
                user_id = @userId
                OR EXISTS (
                    SELECT 1
                    FROM note_collaborators nc
                    WHERE nc.note_id = notes.id
                      AND nc.collaborator_user_id = @userId
                )
            );
            """;

        await using var connection = _connectionFactory.CreateConnection();

        await connection.OpenAsync(cancellationToken); //connection pooling

        await using var command = new NpgsqlCommand(sql, connection);

        command.Parameters.AddWithValue("noteId", noteId);
        command.Parameters.AddWithValue("userId", userId);

        await using var reader =
            await command.ExecuteReaderAsync(cancellationToken);

        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        return MapNote(reader);
    }

    public async Task AddAsync(
        Note note,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            INSERT INTO notes
            (
                id, user_id, title, content, color,
                is_pinned, is_archived, is_trashed,
                created_at_utc, updated_at_utc
            )
            VALUES
            (
                @id, @userId, @title, @content, @color,
                @isPinned, @isArchived, @isTrashed,
                @createdAtUtc, @updatedAtUtc
            );
            """;

        await using var connection =
            _connectionFactory.CreateConnection();

        await connection.OpenAsync(cancellationToken);

        await using var command = new NpgsqlCommand(sql, connection);

        command.Parameters.AddWithValue("id", note.Id);
        command.Parameters.AddWithValue("userId", note.UserId);
        command.Parameters.AddWithValue("title", note.Title);
        command.Parameters.AddWithValue("content", note.Content);

        command.Parameters.AddWithValue("color",
            (object?)note.Color ?? DBNull.Value);

        command.Parameters.AddWithValue("isPinned", note.IsPinned);
        command.Parameters.AddWithValue("isArchived", note.IsArchived);
        command.Parameters.AddWithValue("isTrashed", note.IsTrashed);
        command.Parameters.AddWithValue(
            "createdAtUtc", note.CreatedAtUtc);
        command.Parameters.AddWithValue(
            "updatedAtUtc", note.UpdatedAtUtc);

        await command.ExecuteNonQueryAsync(cancellationToken); //executes an SQL command that does not return a result set (rows), for eg: INSERT,UPDATE,DELETE
    }

    //Saves note changes only if the requesting user owns the note or is its collaborator, and prevents editing a trashed note.
    public async Task<bool> UpdateAsync(
     Note note,
     Guid requestingUserId,
     CancellationToken cancellationToken = default)
    {
        const string sql = """
            UPDATE notes
            SET title = @title,
                content = @content,
                color = @color,
                is_pinned = @isPinned,
                is_archived = @isArchived,
                is_trashed = @isTrashed,
                updated_at_utc = @updatedAtUtc
            WHERE id = @id
              AND is_trashed = FALSE
              AND (
                  user_id = @requestingUserId
                  OR EXISTS (
                      SELECT 1
                      FROM note_collaborators nc
                      WHERE nc.note_id = notes.id
                        AND nc.collaborator_user_id = @requestingUserId
                  )
              );
            """;

        await using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        await using var command = new NpgsqlCommand(sql, connection);

        command.Parameters.AddWithValue("id", note.Id);
        command.Parameters.AddWithValue("requestingUserId", requestingUserId);
        command.Parameters.AddWithValue("title", note.Title);
        command.Parameters.AddWithValue("content", note.Content);
        command.Parameters.AddWithValue(
            "color",
            (object?)note.Color ?? DBNull.Value);
        command.Parameters.AddWithValue("isPinned", note.IsPinned);
        command.Parameters.AddWithValue("isArchived", note.IsArchived);
        command.Parameters.AddWithValue("isTrashed", note.IsTrashed);
        command.Parameters.AddWithValue("updatedAtUtc", note.UpdatedAtUtc);

        var rowsAffected =
            await command.ExecuteNonQueryAsync(cancellationToken);

        return rowsAffected > 0;
    }

    public async Task<bool> DeleteAsync(
        Guid noteId,
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            DELETE FROM notes
            WHERE id = @noteId AND user_id = @userId AND is_trashed = TRUE;
            """;

        await using var connection =
            _connectionFactory.CreateConnection();

        await connection.OpenAsync(cancellationToken);

        await using var command = new NpgsqlCommand(sql, connection);

        command.Parameters.AddWithValue("noteId", noteId);
        command.Parameters.AddWithValue("userId", userId);

        int rowsAffected =
            await command.ExecuteNonQueryAsync(cancellationToken);

        return rowsAffected > 0;
    }

    private static Note MapNote(NpgsqlDataReader reader)
    {
        return new Note
        {
            Id = reader.GetGuid(0),
            UserId = reader.GetGuid(1),
            Title = reader.GetString(2),
            Content = reader.GetString(3),
            Color = reader.IsDBNull(4)
                ? null
                : reader.GetString(4),
            IsPinned = reader.GetBoolean(5),
            IsArchived = reader.GetBoolean(6),
            IsTrashed = reader.GetBoolean(7),
            CreatedAtUtc = reader.GetDateTime(8),
            UpdatedAtUtc = reader.GetDateTime(9)
        };
    }

    public async Task<bool> SetPinnedAsync(
    Guid noteId,
    Guid userId,
    bool isPinned,
    CancellationToken cancellationToken = default)
    {
        await using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = """
        UPDATE notes
        SET is_pinned = @isPinned,
            updated_at_utc = @updatedAtUtc
        WHERE id = @noteId
          AND user_id = @userId
          AND is_trashed = FALSE;
        """;

        await using var command = new NpgsqlCommand(sql, connection);

        command.Parameters.AddWithValue("isPinned", isPinned);
        command.Parameters.AddWithValue("updatedAtUtc", DateTime.UtcNow);
        command.Parameters.AddWithValue("noteId", noteId);
        command.Parameters.AddWithValue("userId", userId);

        var rowsAffected = await command.ExecuteNonQueryAsync(cancellationToken);

        return rowsAffected > 0;
    }


    public async Task<bool> SetArchivedAsync(
    Guid noteId,
    Guid userId,
    bool isArchived,
    CancellationToken cancellationToken = default)
    {
        await using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = """
        UPDATE notes
        SET is_archived = @isArchived,
            updated_at_utc = @updatedAtUtc
        WHERE id = @noteId
          AND user_id = @userId
          AND is_trashed = FALSE;
        """;

        await using var command = new NpgsqlCommand(sql, connection);

        command.Parameters.AddWithValue("isArchived", isArchived);
        command.Parameters.AddWithValue("updatedAtUtc", DateTime.UtcNow);
        command.Parameters.AddWithValue("noteId", noteId);
        command.Parameters.AddWithValue("userId", userId);

        var rowsAffected = await command.ExecuteNonQueryAsync(cancellationToken);

        return rowsAffected > 0;
    }

    public async Task<bool> SetTrashedAsync(
    Guid noteId,
    Guid userId,
    bool isTrashed,
    CancellationToken cancellationToken = default)
    {
        await using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        const string sql = """
        UPDATE notes
        SET is_trashed = @isTrashed,
            is_archived = CASE
                WHEN @isTrashed THEN FALSE
                ELSE is_archived
            END,
            updated_at_utc = @updatedAtUtc
        WHERE id = @noteId
          AND user_id = @userId;
        """;

        await using var command = new NpgsqlCommand(sql, connection);

        command.Parameters.AddWithValue("isTrashed", isTrashed);
        command.Parameters.AddWithValue("updatedAtUtc", DateTime.UtcNow);
        command.Parameters.AddWithValue("noteId", noteId);
        command.Parameters.AddWithValue("userId", userId);

        var rowsAffected = await command.ExecuteNonQueryAsync(cancellationToken);

        return rowsAffected > 0;
    }

    public async Task<IReadOnlyList<Note>> GetByCategoryAsync(
    Guid userId,
    string category,
    CancellationToken cancellationToken = default)
    {
        await using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        string sql = category.ToLowerInvariant() switch
        {
            "active" => """
            SELECT id, user_id, title, content, color,
                   is_pinned, is_archived, is_trashed,
                   created_at_utc, updated_at_utc
            FROM notes
            WHERE (
                user_id = @userId
                OR EXISTS (
                    SELECT 1
                    FROM note_collaborators nc
                    WHERE nc.note_id = notes.id
                      AND nc.collaborator_user_id = @userId
                )
            )
            AND is_archived = FALSE
            AND is_trashed = FALSE
            ORDER BY is_pinned DESC, updated_at_utc DESC;
            """,

            "archived" => """
            SELECT id, user_id, title, content, color,
                   is_pinned, is_archived, is_trashed,
                   created_at_utc, updated_at_utc
            FROM notes
            WHERE (
                user_id = @userId
                OR EXISTS (
                    SELECT 1
                    FROM note_collaborators nc
                    WHERE nc.note_id = notes.id
                      AND nc.collaborator_user_id = @userId
                )
            )
            AND is_archived = TRUE
            AND is_trashed = FALSE
            ORDER BY updated_at_utc DESC;
            """,

            "trashed" => """
            SELECT id, user_id, title, content, color,
                   is_pinned, is_archived, is_trashed,
                   created_at_utc, updated_at_utc
            FROM notes
            WHERE user_id = @userId
              AND is_trashed = TRUE
            ORDER BY updated_at_utc DESC;
            """,

            _ => throw new ArgumentException(
                "Category must be active, archived, or trashed.")
        };

        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("userId", userId);

        var notes = new List<Note>();

        await using var reader =
            await command.ExecuteReaderAsync(cancellationToken);

        while (await reader.ReadAsync(cancellationToken))
        {
            notes.Add(MapNote(reader));
        }

        return notes;
    } //This reuses the existing MapNote(reader) method in your repository. The SQL is selected from fixed strings, and the user ID is passed as a SQL parameter.


    //collaborator sql commands

    public async Task<CollaboratorAddStatus> AddCollaboratorAsync(
    Guid noteId,
    Guid ownerUserId,
    Guid collaboratorUserId,
    CancellationToken cancellationToken = default)
    {
        const string sql = """
            INSERT INTO note_collaborators
                (note_id, collaborator_user_id, created_at_utc)
            SELECT @noteId, @collaboratorUserId, @createdAtUtc
            WHERE EXISTS (
                SELECT 1
                FROM notes
                WHERE id = @noteId
                  AND user_id = @ownerUserId
            )
            ON CONFLICT (note_id, collaborator_user_id) DO NOTHING;
            """;

        await using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("noteId", noteId);
        command.Parameters.AddWithValue("ownerUserId", ownerUserId);
        command.Parameters.AddWithValue("collaboratorUserId", collaboratorUserId);
        command.Parameters.AddWithValue("createdAtUtc", DateTime.UtcNow);

        var rowsAffected = await command.ExecuteNonQueryAsync(cancellationToken);

        if (rowsAffected > 0)
        {
            return CollaboratorAddStatus.Added;
        }

        // Distinguish a missing/non-owned note from an existing collaborator.
        const string noteExistsSql = """
            SELECT EXISTS (
                SELECT 1
                FROM notes
                WHERE id = @noteId
                  AND user_id = @ownerUserId
            );
            """;

        await using var checkCommand = new NpgsqlCommand(noteExistsSql, connection);
        checkCommand.Parameters.AddWithValue("noteId", noteId);
        checkCommand.Parameters.AddWithValue("ownerUserId", ownerUserId);

        var noteExists = (bool)(await checkCommand.ExecuteScalarAsync(cancellationToken)
            ?? false);

        return noteExists
            ? CollaboratorAddStatus.AlreadyCollaborator
            : CollaboratorAddStatus.NoteNotFound;
    }

    //Returns the collaborator IDs for a note owned by the caller; returns null if the caller doesn’t own or the note doesn’t exist.
    public async Task<IReadOnlyList<Guid>?> GetCollaboratorsAsync(
        Guid ownerUserId,
        Guid noteId,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT nc.collaborator_user_id
            FROM note_collaborators AS nc
            INNER JOIN notes AS n ON n.id = nc.note_id
            WHERE n.id = @noteId
              AND n.user_id = @ownerUserId
            ORDER BY nc.created_at_utc;
            """;

        await using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        // Check ownership separately so an empty list means an owned note
        // with no collaborators, while null means no owned note was found.
        const string noteExistsSql = """
            SELECT EXISTS (
                SELECT 1
                FROM notes
                WHERE id = @noteId
                  AND user_id = @ownerUserId
            );
            """;

        await using var checkCommand = new NpgsqlCommand(noteExistsSql, connection);
        checkCommand.Parameters.AddWithValue("noteId", noteId);
        checkCommand.Parameters.AddWithValue("ownerUserId", ownerUserId);

        var noteExists = (bool)(await checkCommand.ExecuteScalarAsync(cancellationToken)
            ?? false);

        if (!noteExists)
        {
            return null;
        }

        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("noteId", noteId);
        command.Parameters.AddWithValue("ownerUserId", ownerUserId);

        var collaboratorIds = new List<Guid>();

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            collaboratorIds.Add(reader.GetGuid(0));
        }

        return collaboratorIds;
    }
    //Removes a collaborator from a note only when the caller owns it.
    public async Task<bool> RemoveCollaboratorAsync(
        Guid ownerUserId,
        Guid noteId,
        Guid collaboratorUserId,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            DELETE FROM note_collaborators AS nc
            USING notes AS n
            WHERE nc.note_id = n.id
              AND n.id = @noteId
              AND n.user_id = @ownerUserId
              AND nc.collaborator_user_id = @collaboratorUserId;
            """;

        await using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("noteId", noteId);
        command.Parameters.AddWithValue("ownerUserId", ownerUserId);
        command.Parameters.AddWithValue("collaboratorUserId", collaboratorUserId);

        var rowsAffected = await command.ExecuteNonQueryAsync(cancellationToken);
        return rowsAffected > 0;
    }

}
