using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using RabbitMQ.Client;
using RabbitMQ.Client.Exceptions;
using Testcontainers.RabbitMq;

namespace BirraPoint.Api.IntegrationTests.TestHost;

/// <summary>A real RabbitMQ for the tests of the broker transport (FR-402). Each host takes a virtual host of its own, so
/// queues are never shared. <see cref="StopBrokerAsync"/> stops the broker and keeps the container, so its port stays.</summary>
internal sealed class RabbitMqServer : IAsyncDisposable
{
    public const string Password = "only-for-tests-7f3a";

    private const string User = "birrapoint";

    private static readonly Lazy<Task<RabbitMqServer>> OneForAll = new(StartSharedAsync);

    private readonly RabbitMqContainer _container =
        new RabbitMqBuilder("rabbitmq:4-management").WithUsername(User).WithPassword(Password).WithPortBinding(15672, assignRandomHostPort: true).Build();

    /// <summary>The server of the run, started on first use. A test that stops the broker starts one of its own.</summary>
    public static Task<RabbitMqServer> SharedAsync() => OneForAll.Value;

    public static async Task<RabbitMqServer> StartAsync()
    {
        var server = new RabbitMqServer();
        await server._container.StartAsync().ConfigureAwait(false);
        return server;
    }

    public ValueTask DisposeAsync() => _container.DisposeAsync();

    /// <summary>A new virtual host; returns its address.</summary>
    public async Task<string> NewVirtualHostAsync()
    {
        var name = $"vh{Guid.NewGuid():N}";
        using var management = Management();
        using var created = await management.PutAsync(new Uri($"api/vhosts/{name}", UriKind.Relative), content: null, TestContext.Current.CancellationToken);
        created.EnsureSuccessStatusCode();
        using var allowed = await management.PutAsJsonAsync(
            new Uri($"api/permissions/{name}/{User}", UriKind.Relative),
            new { configure = ".*", write = ".*", read = ".*" }, TestContext.Current.CancellationToken);
        allowed.EnsureSuccessStatusCode();
        return $"amqp://{User}:{Password}@{_container.Hostname}:{_container.GetMappedPublicPort(5672)}/{name}";
    }

    /// <summary>Messages waiting in a queue, or null when it does not exist.</summary>
    public static async Task<long?> WaitingAsync(string address, string queue)
    {
        await using var connection = await ConnectAsync(address);
        await using var channel = await connection.CreateChannelAsync(cancellationToken: TestContext.Current.CancellationToken);
        try
        {
            return (await channel.QueueDeclarePassiveAsync(queue, TestContext.Current.CancellationToken)).MessageCount;
        }
        catch (OperationInterruptedException ex) when (ex.ShutdownReason?.ReplyCode == 404)
        {
            return null;
        }
    }

    public static async Task DeleteQueueAsync(string address, string queue)
    {
        await using var connection = await ConnectAsync(address);
        await using var channel = await connection.CreateChannelAsync(cancellationToken: TestContext.Current.CancellationToken);
        await channel.QueueDeleteAsync(queue, cancellationToken: TestContext.Current.CancellationToken);
    }

    /// <summary>Whether an exchange survives a restart of the broker, or null when it does not exist.</summary>
    public async Task<bool?> ExchangeIsPermanentAsync(string address, string exchange)
    {
        using var management = Management();
        using var response = await management.GetAsync(
            new Uri($"api/exchanges{new Uri(address).AbsolutePath}/{exchange}", UriKind.Relative), TestContext.Current.CancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        var body = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        return body.GetProperty("durable").GetBoolean() && !body.GetProperty("auto_delete").GetBoolean();
    }

    public Task StopBrokerAsync() => ControlAsync("stop_app");

    public Task StartBrokerAsync() => ControlAsync("start_app");

    private async Task ControlAsync(string command)
    {
        var result = await _container.ExecAsync(["rabbitmqctl", command], TestContext.Current.CancellationToken);
        Assert.True(result.ExitCode == 0, $"rabbitmqctl {command} failed: {result.Stderr}");
    }

    private static Task<IConnection> ConnectAsync(string address) =>
        new ConnectionFactory { Uri = new Uri(address) }.CreateConnectionAsync(TestContext.Current.CancellationToken);

    private HttpClient Management()
    {
        var client = new HttpClient { BaseAddress = new Uri($"http://{_container.Hostname}:{_container.GetMappedPublicPort(15672)}/") };
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{User}:{Password}")));
        return client;
    }

    private static async Task<RabbitMqServer> StartSharedAsync()
    {
        var server = await StartAsync().ConfigureAwait(false);
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
#pragma warning disable CA1031 // Best effort at shutdown.
            try
            {
                server.DisposeAsync().AsTask().GetAwaiter().GetResult();
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Stopping the shared RabbitMQ failed: {ex.Message}");
            }
#pragma warning restore CA1031
        };
        return server;
    }
}
