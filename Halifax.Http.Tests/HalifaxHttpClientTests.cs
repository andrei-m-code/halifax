using System.Net;
using System.Text;
using Halifax.Domain;
using Halifax.Domain.Exceptions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Serilog;
using Serilog.Core;
using Serilog.Events;

namespace Halifax.Http.Tests;

public record Item(string Name, int Count);

public class StubHandler(HttpStatusCode status, string body) : HttpMessageHandler
{
    public HttpRequestMessage? Request { get; private set; }
    public string? RequestBody { get; private set; }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Request = request;
        RequestBody = request.Content == null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
        return new HttpResponseMessage(status)
        {
            RequestMessage = request,
            Content = new StringContent(body, Encoding.UTF8, "application/json")
        };
    }
}

public class ItemClient(HttpClient http) : HalifaxHttpClient(http)
{
    public HttpClient Http => http;

    public Task<Item> GetAsync() => SendAsync<Item>(CreateMessage(HttpMethod.Get, "/items/1"));

    public Task<HttpStatusCode> PostAsync(Item item) => SendAsync(CreateMessage(HttpMethod.Post, "/items", item));
}

[TestFixture]
public class HalifaxHttpClientTests
{
    private sealed class CollectingSink : ILogEventSink
    {
        public List<LogEvent> Events { get; } = [];
        public void Emit(LogEvent logEvent) => Events.Add(logEvent);
    }

    private readonly CollectingSink log = new();

    [SetUp]
    public void CollectLogs()
    {
        log.Events.Clear();
        L.Configure(new LoggerConfiguration().MinimumLevel.Debug().WriteTo.Sink(log));
    }

    private static (ItemClient Client, StubHandler Handler) Create(HttpStatusCode status, string body)
    {
        var handler = new StubHandler(status, body);
        return (new ItemClient(new HttpClient(handler) { BaseAddress = new Uri("https://items.test") }), handler);
    }

    [Test]
    public async Task Send_ReturnsTheDataOfTheEnvelope()
    {
        var (client, handler) = Create(HttpStatusCode.OK, """{"success":true,"data":{"name":"a","count":2}}""");

        Assert.That(await client.GetAsync(), Is.EqualTo(new Item("a", 2)));
        Assert.That(handler.Request!.RequestUri, Is.EqualTo(new Uri("https://items.test/items/1")));
        Assert.That(handler.RequestBody, Is.Null);
    }

    [Test]
    public async Task SendWithoutType_SendsJsonAndReturnsTheStatus_EvenForErrors()
    {
        var (client, handler) = Create(HttpStatusCode.InternalServerError, "");

        Assert.That(await client.PostAsync(new Item("a", 2)), Is.EqualTo(HttpStatusCode.InternalServerError));
        Assert.That(handler.RequestBody, Is.EqualTo("""{"name":"a","count":2}"""));
        Assert.That(handler.Request!.Content!.Headers.ContentType!.ToString(), Is.EqualTo("application/json; charset=utf-8"));
    }

    [Test]
    public async Task UnreadableBody_Throws_AndLogsTheCause()
    {
        var (client, _) = Create(HttpStatusCode.OK, "not json");

        var error = await Assert.ThrowsAsync<Exception>(client.GetAsync);

        Assert.That(error!.Message, Is.EqualTo("Error reading the response of the ItemClient"));
        var entry = log.Events.Single();
        Assert.That(entry.Exception, Is.InstanceOf<System.Text.Json.JsonException>());
        Assert.That(entry.RenderMessage(), Is.EqualTo("Error parsing the response. https://items.test/items/1"));
    }

    // The documented behavior today: the error envelope does not deserialize, so callers get a plain Exception.
    [TestCase(HttpStatusCode.BadRequest, "Error reading the response of the ItemClient")]
    [TestCase(HttpStatusCode.Unauthorized, "Error reading the response of the ItemClient")]
    [TestCase(HttpStatusCode.NotFound, "Error reading the response of the ItemClient")]
    [TestCase(HttpStatusCode.InternalServerError, "Unsuccessful request. ItemClient. HTTP InternalServerError")]
    public async Task ErrorStatus_ThrowsAPlainException(HttpStatusCode status, string message)
    {
        var body = Core.Helpers.Json.Serialize(ApiResponse.With(new HalifaxException("Bad input"), includeTrace: false))!;
        var (client, _) = Create(status, body);

        var error = await Assert.ThrowsAsync<Exception>(client.GetAsync);

        Assert.That(error!.Message, Is.EqualTo(message));
    }

    [Test]
    public async Task ErrorBody_IsLoggedAsItIs()
    {
        // As a message template this would lose a brace: "}}" is an escaped "}".
        const string body = """{"a":{"b":1},"c":"{Name}","d":{"e":{}}}""";
        var (client, _) = Create(HttpStatusCode.InternalServerError, body);

        await Assert.ThrowsAsync<Exception>(client.GetAsync);

        Assert.That(log.Events.Single().RenderMessage(),
            Is.EqualTo($"ItemClient: Request error. InternalServerError\r\n{body}"));
    }

    [Test]
    public void Registration_SetsBaseUrlTokenAndCallsConfigure()
    {
        var services = new ServiceCollection();
        services.AddHalifaxHttpClient<ItemClient>("https://items.test", "token", http => http.Timeout = TimeSpan.FromSeconds(7));

        using var provider = services.BuildServiceProvider();
        var http = provider.GetRequiredService<ItemClient>().Http;

        Assert.That(http.BaseAddress, Is.EqualTo(new Uri("https://items.test")));
        Assert.That(http.DefaultRequestHeaders.Authorization!.ToString(), Is.EqualTo("Bearer token"));
        Assert.That(http.Timeout, Is.EqualTo(TimeSpan.FromSeconds(7)));
    }

    [TestCase(null, "trace-1")]
    [TestCase("explicit", "explicit")]
    public async Task CorrelationId_IsForwarded_UnlessAlreadySet(string? existing, string expected)
    {
        var accessor = new HttpContextAccessor { HttpContext = new DefaultHttpContext { TraceIdentifier = "trace-1" } };
        var stub = new StubHandler(HttpStatusCode.OK, "");
        using var http = new HttpClient(new CorrelationIdDelegatingHandler(accessor) { InnerHandler = stub });
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://items.test");
        if (existing != null) request.Headers.Add("X-Correlation-Id", existing);

        await http.SendAsync(request);

        Assert.That(stub.Request!.Headers.GetValues("X-Correlation-Id").Single(), Is.EqualTo(expected));
    }
}
