using System.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using TutorManagement.Api.Middleware;

namespace TutorManagement.IntegrationTests;

public sealed class CorrelationIdMiddlewareTests
{
    [Theory]
    [InlineData("abc-123", true)]
    [InlineData("A.b_c-9", true)]
    [InlineData("", false)]
    [InlineData("has space", false)]
    [InlineData("trailing-newline\n", false)]
    [InlineData("line\r\nInjected: header", false)]
    [InlineData("{\"json\":1}", false)]
    [InlineData("tiếng-việt", false)]
    public void Only_short_plain_client_ids_are_accepted(string value, bool accepted) =>
        Assert.Equal(accepted ? value : null, CorrelationIdMiddleware.ReadClientId(value));

    [Fact]
    public void Client_id_longer_than_64_characters_is_ignored()
    {
        Assert.NotNull(CorrelationIdMiddleware.ReadClientId(new string('a', 64)));
        Assert.Null(CorrelationIdMiddleware.ReadClientId(new string('a', 65)));
    }

    [Fact]
    public async Task Activity_trace_id_replaces_the_client_id_and_the_client_id_goes_to_the_log_scope()
    {
        var logger = new ScopeRecordingLogger();
        string? seenInside = null;
        var middleware = new CorrelationIdMiddleware(context =>
        {
            seenInside = context.TraceIdentifier;
            return Task.CompletedTask;
        }, logger);
        using var activity = new Activity("correlation-test").SetIdFormat(ActivityIdFormat.W3C).Start();
        var context = new DefaultHttpContext();
        context.Request.Headers[CorrelationIdMiddleware.HeaderName] = "client-7";

        await middleware.InvokeAsync(context);

        var expected = activity.TraceId.ToHexString();
        Assert.Equal(expected, context.TraceIdentifier);
        Assert.Equal(expected, seenInside);
        Assert.Equal(expected, context.Response.Headers[CorrelationIdMiddleware.HeaderName].ToString());
        var scope = Assert.Single(logger.Scopes);
        Assert.Equal("client-7", scope["ClientCorrelationId"]);
    }

    [Fact]
    public async Task Without_an_activity_the_server_identifier_is_kept_and_a_bad_client_id_opens_no_scope()
    {
        var previous = Activity.Current;
        Activity.Current = null;
        try
        {
            var logger = new ScopeRecordingLogger();
            var middleware = new CorrelationIdMiddleware(_ => Task.CompletedTask, logger);
            var context = new DefaultHttpContext { TraceIdentifier = "0HN-server:00000001" };
            context.Request.Headers[CorrelationIdMiddleware.HeaderName] = new string('x', 500);

            await middleware.InvokeAsync(context);

            Assert.Equal("0HN-server:00000001", context.TraceIdentifier);
            Assert.Equal("0HN-server:00000001", context.Response.Headers[CorrelationIdMiddleware.HeaderName].ToString());
            Assert.Empty(logger.Scopes);
        }
        finally
        {
            Activity.Current = previous;
        }
    }

    private sealed class ScopeRecordingLogger : ILogger<CorrelationIdMiddleware>
    {
        public List<IReadOnlyDictionary<string, object>> Scopes { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull
        {
            if (state is IReadOnlyDictionary<string, object> values) Scopes.Add(values);
            return null;
        }

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
        }
    }
}
