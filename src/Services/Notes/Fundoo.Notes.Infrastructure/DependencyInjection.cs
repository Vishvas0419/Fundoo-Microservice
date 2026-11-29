using Fundoo.Notes.Application.Interfaces;
using Fundoo.Notes.Application.Services;
using Fundoo.Notes.Infrastructure.Caching;
using Fundoo.Notes.Infrastructure.Database;
using Fundoo.Notes.Infrastructure.Repositories;
using Fundoo.Notes.Infrastructure.Users;
using Microsoft.Extensions.Caching.StackExchangeRedis;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Fundoo.Notes.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddNotesInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddSingleton<IDbConnectionFactory, NpgsqlConnectionFactory>();

        services.AddScoped<INoteRepository, NoteRepository>();
        services.AddScoped<INoteService, NoteService>();
        services.AddScoped<ILabelRepository, LabelRepository>();
        services.AddScoped<ILabelService, LabelService>();
        services.AddScoped<INoteLabelRepository, NoteLabelRepository>();

        var redisConnectionString = configuration["Redis:ConnectionString"];

        if (string.IsNullOrWhiteSpace(redisConnectionString))
        {
            throw new InvalidOperationException(
                "Redis connection string is not configured.");
        }

        services.AddStackExchangeRedisCache(options =>
        {
            options.Configuration = redisConnectionString;
            options.InstanceName = "FundooNotes:";
        });

        services.AddScoped<INoteCache, RedisNoteCache>();

        var userServiceBaseUrl = configuration["UserService:BaseUrl"];
        var userServiceKey = configuration["UserService:ServiceKey"];

        if (string.IsNullOrWhiteSpace(userServiceBaseUrl) ||
            !Uri.TryCreate(userServiceBaseUrl, UriKind.Absolute, out var userServiceUri))
        {
            throw new InvalidOperationException(
                "UserService:BaseUrl must be configured as an absolute URL.");
        }

        if (string.IsNullOrWhiteSpace(userServiceKey))
        {
            throw new InvalidOperationException(
                "UserService:ServiceKey is not configured.");
        }

        services.AddHttpClient<IUserDirectoryClient, HttpUserDirectoryClient>(
            client =>
            {
                client.BaseAddress = userServiceUri;
                client.DefaultRequestHeaders.Add(
                    "X-Fundoo-Service-Key",
                    userServiceKey);
            });

        return services;
    }
}