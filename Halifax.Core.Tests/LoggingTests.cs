using Serilog;
using Serilog.Core;
using Serilog.Events;

namespace Halifax.Core.Tests;

public class LoggingTests
{
    private sealed class CollectingSink : ILogEventSink, IDisposable
    {
        public List<string> Messages { get; } = [];
        public bool IsDisposed { get; private set; }
        public void Emit(LogEvent logEvent) => Messages.Add(logEvent.RenderMessage());
        public void Dispose() => IsDisposed = true;
    }

    // L is static and the first step needs its default configuration, so the steps share one test.
    [Test]
    public void Configure_WorksAtAnyTime()
    {
        Configure_AfterTheFirstLog_KeepsEarlierChanges();
        Configure_WithANewConfiguration_ReplacesTheLogger();
        Configure_ChangingAReplacedConfigurationInUse_ThrowsAndKeepsLogging();
    }

    private static void Configure_AfterTheFirstLog_KeepsEarlierChanges()
    {
        List<CollectingSink> first = [];
        var second = new CollectingSink();

        L.Info("starts the logger");
        L.Configure(config =>
        {
            first.Add(new CollectingSink());
            config.WriteTo.Sink(first[^1]);
        });
        L.Info("one");
        L.Configure(config => config.WriteTo.Sink(second));
        L.Info("two");

        Assert.That(first, Has.Count.EqualTo(2));
        Assert.That(first[0].Messages, Is.EqualTo(new[] { "one" }));
        Assert.That(first[0].IsDisposed, Is.True);
        Assert.That(first[1].Messages, Is.EqualTo(new[] { "two" }));
        Assert.That(second.Messages, Is.EqualTo(new[] { "two" }));
    }

    private static void Configure_WithANewConfiguration_ReplacesTheLogger()
    {
        var before = new CollectingSink();
        var after = new CollectingSink();

        L.Configure(new LoggerConfiguration().WriteTo.Sink(before));
        L.Info("one");
        L.Configure(new LoggerConfiguration().WriteTo.Sink(after));
        L.Info("two");

        Assert.That(before.Messages, Is.EqualTo(new[] { "one" }));
        Assert.That(before.IsDisposed, Is.False);
        Assert.That(after.Messages, Is.EqualTo(new[] { "two" }));
    }

    private static void Configure_ChangingAReplacedConfigurationInUse_ThrowsAndKeepsLogging()
    {
        var sink = new CollectingSink();
        L.Configure(new LoggerConfiguration().WriteTo.Sink(sink));
        L.Info("one");

        Assert.Throws<InvalidOperationException>(() => L.Configure(config => config.MinimumLevel.Verbose()));

        L.Info("two");
        Assert.That(sink.Messages, Is.EqualTo(new[] { "one", "two" }));
    }
}
