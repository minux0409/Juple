using Juple.Api.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.Logging;

namespace Juple.UnitTests;

public sealed class RequestFailureLogTests
{
    [Fact]
    public async Task A_refusal_is_logged_by_route_template_and_code_without_any_request_value()
    {
        var logs = new CapturingLoggers();
        var middleware = new RequestFailureLogMiddleware(
            context =>
            {
                var problem = new ProblemDetails { Status = 403 };
                problem.Extensions["code"] = "termsAcceptanceRequired";
                RequestFailureLogMiddleware.RememberErrorCode(context, problem);
                context.Response.StatusCode = 403;
                return Task.CompletedTask;
            },
            new RequestFailureLogThrottle(),
            TimeProvider.System,
            logs);
        var context = new DefaultHttpContext();
        context.Request.Method = "GET";
        context.Request.Path = "/api/v1/public-shares/secret-token";
        context.Request.QueryString = new QueryString("?email=a@b.c");
        context.Request.Headers.Authorization = "Bearer secret";
        context.SetEndpoint(new RouteEndpoint(_ => Task.CompletedTask, RoutePatternFactory.Parse("api/v1/public-shares/{publicId}"), 0, null, null));

        await middleware.InvokeAsync(context);

        var (level, message) = Assert.Single(logs.Entries);
        Assert.Equal(LogLevel.Information, level);
        Assert.Contains("Route=api/v1/public-shares/{publicId}", message);
        Assert.Contains("Status=403 Code=termsAcceptanceRequired", message);
        Assert.DoesNotContain("secret", message);
        Assert.DoesNotContain("a@b.c", message);
    }

    [Fact]
    public async Task Success_logs_nothing_and_an_unhandled_exception_is_an_error_without_its_message()
    {
        var logs = new CapturingLoggers();
        var ok = new RequestFailureLogMiddleware(_ => Task.CompletedTask, new(), TimeProvider.System, logs);
        await ok.InvokeAsync(new DefaultHttpContext());
        Assert.Empty(logs.Entries);

        var failing = new RequestFailureLogMiddleware(_ => throw new InvalidOperationException("secret"), new(), TimeProvider.System, logs);
        await Assert.ThrowsAsync<InvalidOperationException>(() => failing.InvokeAsync(new DefaultHttpContext()));
        var (level, message) = Assert.Single(logs.Entries);
        Assert.Equal(LogLevel.Error, level);
        Assert.Contains("Status=500", message);
        Assert.DoesNotContain("secret", message);
    }

    [Fact]
    public void Repeats_are_capped_per_minute_and_the_next_line_reports_what_was_left_out()
    {
        var throttle = new RequestFailureLogThrottle();
        var now = new DateTimeOffset(2026, 12, 4, 0, 0, 0, TimeSpan.Zero);
        for (var i = 0; i < RequestFailureLogThrottle.PerMinute; i++)
        {
            Assert.True(throttle.TryAcquire("k", now, out _));
        }

        Assert.False(throttle.TryAcquire("k", now, out _));
        Assert.False(throttle.TryAcquire("k", now, out _));
        Assert.True(throttle.TryAcquire("k", now.AddMinutes(1), out var suppressed));
        Assert.Equal(2, suppressed);
    }

    private sealed class CapturingLoggers : ILoggerFactory, ILogger
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];
        public void AddProvider(ILoggerProvider provider) { }
        public ILogger CreateLogger(string categoryName) => this;
        public void Dispose() { }
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Entries.Add((logLevel, formatter(state, exception)));
    }
}
