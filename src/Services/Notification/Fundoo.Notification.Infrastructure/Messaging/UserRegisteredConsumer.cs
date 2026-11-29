
using System.Text.Json;
using System.Diagnostics;
using System.Text;
using Confluent.Kafka;
using Fundoo.Contracts.Events;
using Fundoo.Observability;
using Fundoo.Notification.Application.Interfaces;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OpenTelemetry;
using OpenTelemetry.Context.Propagation;

namespace Fundoo.Notification.Infrastructure.Messaging;

public sealed class UserRegisteredConsumer : BackgroundService
{
    private readonly IConfiguration _configuration;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<UserRegisteredConsumer> _logger;

    public UserRegisteredConsumer(
        IConfiguration configuration,
        IServiceScopeFactory scopeFactory,
        ILogger<UserRegisteredConsumer> logger)
    {
        _configuration = configuration;
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(
        CancellationToken stoppingToken)
    {
        var consumerConfig = new ConsumerConfig
        {
            BootstrapServers =
                _configuration["Kafka:BootstrapServers"],

            GroupId =
                _configuration["Kafka:GroupId"],

            AutoOffsetReset = AutoOffsetReset.Latest,

            EnableAutoCommit = false,

            EnableAutoOffsetStore = false
        };

        var topic =
            _configuration["Kafka:UserRegisteredTopic"]
            ?? throw new InvalidOperationException(
                "Kafka topic is not configured.");

        using var consumer =
            new ConsumerBuilder<Ignore, string>(
                consumerConfig).Build();

        consumer.Subscribe(topic);

        _logger.LogInformation(
    "Kafka consumer subscribed to {Topic}. Waiting for messages.",
    topic);
        await Task.Yield(); //This ensures the background service yields control instead of continuing into the blocking consumer loop during synchronous startup.

        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                ConsumeResult<Ignore, string> result;

                try
                {
                    result = consumer.Consume(stoppingToken);
                    _logger.LogInformation(
                        "Kafka message received. Partition: {Partition}, Offset: {Offset}",
                        result.Partition.Value,
                        result.Offset.Value);
                }
                catch (ConsumeException ex)
                {
                    _logger.LogSanitizedFailure(
                        ex,
                        "kafka.consume");

                    continue;
                }

                Activity? processingActivity = null;
                try
                {
                    var parentContext = Propagators.DefaultTextMapPropagator.Extract(
                        default,
                        result.Message.Headers ?? new Headers(),
                        GetKafkaHeader).ActivityContext;
                    processingActivity = FundooTelemetry.ActivitySource.StartActivity(
                        "process " + topic,
                        ActivityKind.Consumer,
                        parentContext);
                    processingActivity?.SetTag("messaging.system", "kafka");
                    processingActivity?.SetTag("messaging.destination.name", topic);
                    processingActivity?.SetTag("messaging.operation.type", "process");

                    var registeredEvent =
                        JsonSerializer.Deserialize<UserRegisteredEvent>(
                            result.Message.Value)
                        ?? throw new InvalidOperationException(
                            "Invalid UserRegistered event.");

                    using var scope =
                        _scopeFactory.CreateScope();

                    var notificationService =
                        scope.ServiceProvider
                            .GetRequiredService<INotificationService>();

                    await notificationService.SendEmailAsync(
                        registeredEvent.Email,
                        $"Welcome {registeredEvent.FirstName}",
                        $"Hello {registeredEvent.FirstName}, welcome to Fundoo!",
                        stoppingToken);

                    // Commit only after successful email processing.
                    consumer.Commit(result);

                    _logger.LogInformation(
                        "Welcome email processed");
                }
                catch (Exception ex)
                {
                    processingActivity?.SetStatus(ActivityStatusCode.Error);
                    _logger.LogSanitizedFailure(
                        ex,
                        "kafka.process_user_registered");

                    // Do not commit a failed message.
                    // Stop this consumer so the message can be
                    // processed again when the service restarts.
                    throw;
                }
                finally
                {
                    processingActivity?.Dispose();
                }
            }
        }
        finally
        {
            consumer.Close();
        }
    }

    private static IEnumerable<string> GetKafkaHeader(Headers headers, string key)
    {
        var header = headers.LastOrDefault(candidate => candidate.Key == key);
        var value = header?.GetValueBytes();

        return value is null
            ? Array.Empty<string>()
            : new[] { Encoding.UTF8.GetString(value) };
    }
}
