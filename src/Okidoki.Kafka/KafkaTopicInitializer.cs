using Confluent.Kafka;
using Confluent.Kafka.Admin;
using Microsoft.Extensions.Hosting;

namespace Okidoki.Kafka;

public sealed class KafkaTopicInitializer(KafkaProducerOptions options) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        var deadline = DateTimeOffset.UtcNow.AddSeconds(30);
        while (true)
        {
            using var admin = new AdminClientBuilder(new AdminClientConfig
            {
                BootstrapServers = KafkaProducerOptions.Require(
                    options.BootstrapServers,
                    nameof(options.BootstrapServers)),
                ClientId = $"{options.ClientId}-admin",
            }).Build();

            try
            {
                await admin.CreateTopicsAsync(
                    [
                        new TopicSpecification
                        {
                            Name = KafkaProducerOptions.Require(
                                options.Topic,
                                nameof(options.Topic)),
                            NumPartitions = 1,
                            ReplicationFactor = 1,
                        },
                    ],
                    new CreateTopicsOptions
                    {
                        OperationTimeout = TimeSpan.FromSeconds(5),
                    });
                return;
            }
            catch (CreateTopicsException exception)
                when (exception.Results.All(
                    result => result.Error.Code == ErrorCode.TopicAlreadyExists))
            {
                return;
            }
            catch (KafkaException) when (DateTimeOffset.UtcNow < deadline)
            {
                await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken);
            }
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
