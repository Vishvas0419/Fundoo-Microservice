using System.Diagnostics;
using OpenTelemetry;

namespace Fundoo.Observability;

public sealed class SensitiveTelemetryActivityProcessor : BaseProcessor<Activity>
{
    public override void OnEnd(Activity activity)
    {
        // Npgsql 8 exposes command text on the Activity. Derive only the SQL
        // verb, then remove the command text before any exporter sees the span.
        var operation = GetTagValue(activity, "db.operation")
            ?? GetTagValue(activity, "db.statement")
            ?? GetTagValue(activity, "db.query.text");
        var safeOperation = GetOperation(operation);
        if (safeOperation is not null)
        {
            activity.SetTag("db.operation", safeOperation);
        }

        // Route templates remain available as http.route; raw paths can contain IDs.
        activity.SetTag("url.full", null);
        activity.SetTag("url.path", null);
        activity.SetTag("url.query", null);
        activity.SetTag("user_agent.original", null);
        if (!string.IsNullOrWhiteSpace(activity.StatusDescription))
        {
            activity.SetStatus(activity.Status, null);
        }
        // SQL can contain literal values; connection attributes can contain
        // connection-string details. Keep database span timing and status.
        activity.SetTag("db.query.text", null);
        activity.SetTag("db.statement", null);
        activity.SetTag("db.query", null);
        activity.SetTag("db.user", null);
        activity.SetTag("db.connection_string", null);
        activity.SetTag("db.npgsql.data_source", null);

        // Parameter keys and exception messages can contain user data or SQL.
        // Retain exception.type / error.type and safe database status codes.
        string? safeSqlState = null;
        var tags = activity.TagObjects.ToArray();
        foreach (var tag in tags)
        {
            var key = tag.Key;
            var isSqlStateTag = key.Equals("db.sqlstate", StringComparison.OrdinalIgnoreCase)
                || key.Equals("postgresql.sqlstate", StringComparison.OrdinalIgnoreCase)
                || key.Equals("sqlstate", StringComparison.OrdinalIgnoreCase);
            var isErrorType = key.Equals("error.type", StringComparison.OrdinalIgnoreCase);
            if (isSqlStateTag || isErrorType)
            {
                var sqlState = tag.Value?.ToString();
                if (IsSqlState(sqlState))
                {
                    safeSqlState = sqlState;
                }
            }

            if (key.Contains("parameter", StringComparison.OrdinalIgnoreCase)
                || key.Equals("exception.message", StringComparison.OrdinalIgnoreCase)
                || key.Equals("exception.stacktrace", StringComparison.OrdinalIgnoreCase)
                || key.Equals("db.password", StringComparison.OrdinalIgnoreCase)
                || isSqlStateTag)
            {
                activity.SetTag(key, null);
            }
        }

        if (safeSqlState is not null)
        {
            activity.SetTag("db.sqlstate", safeSqlState);
        }
    }

    private static string? GetTagValue(Activity activity, string key) =>
        activity.GetTagItem(key)?.ToString();

    private static string? GetOperation(string? sql)
    {
        if (string.IsNullOrWhiteSpace(sql))
        {
            return null;
        }

        var depth = 0;
        for (var index = 0; index < sql.Length;)
        {
            var current = sql[index];
            if (char.IsWhiteSpace(current) || current == ';')
            {
                index++;
                continue;
            }

            if (current == '-' && index + 1 < sql.Length && sql[index + 1] == '-')
            {
                index += 2;
                while (index < sql.Length && sql[index] is not '\r' and not '\n') index++;
                continue;
            }

            if (current == '/' && index + 1 < sql.Length && sql[index + 1] == '*')
            {
                index += 2;
                var commentDepth = 1;
                while (index < sql.Length && commentDepth > 0)
                {
                    if (index + 1 < sql.Length && sql[index] == '/' && sql[index + 1] == '*')
                    {
                        commentDepth++;
                        index += 2;
                    }
                    else if (index + 1 < sql.Length && sql[index] == '*' && sql[index + 1] == '/')
                    {
                        commentDepth--;
                        index += 2;
                    }
                    else
                    {
                        index++;
                    }
                }
                continue;
            }

            if (current == '\'' || current == '"')
            {
                var quote = current;
                index++;
                while (index < sql.Length)
                {
                    if (sql[index] == quote)
                    {
                        if (index + 1 < sql.Length && sql[index + 1] == quote)
                        {
                            index += 2;
                            continue;
                        }
                        index++;
                        break;
                    }
                    index++;
                }
                continue;
            }

            if (current == '$')
            {
                var delimiterEnd = sql.IndexOf('$', index + 1);
                if (delimiterEnd > index && (delimiterEnd == index + 1
                    || sql[(index + 1)..delimiterEnd].All(c => char.IsLetterOrDigit(c) || c == '_')))
                {
                    var delimiter = sql[index..(delimiterEnd + 1)];
                    var bodyEnd = sql.IndexOf(delimiter, delimiterEnd + 1, StringComparison.Ordinal);
                    if (bodyEnd >= 0)
                    {
                        index = bodyEnd + delimiter.Length;
                        continue;
                    }
                }
            }

            if (current == '(')
            {
                depth++;
                index++;
                continue;
            }
            if (current == ')')
            {
                depth = Math.Max(0, depth - 1);
                index++;
                continue;
            }

            if (char.IsLetter(current))
            {
                var start = index++;
                while (index < sql.Length && (char.IsLetterOrDigit(sql[index]) || sql[index] == '_')) index++;
                if (depth == 0)
                {
                    var word = sql[start..index].ToUpperInvariant();
                    if (word is "SELECT" or "INSERT" or "UPDATE" or "DELETE")
                    {
                        return word;
                    }
                }
                continue;
            }

            index++;
        }

        return null;
    }

    private static bool IsSqlState(string? value) =>
        value is { Length: 5 } && value.All(char.IsAsciiLetterOrDigit);
}
