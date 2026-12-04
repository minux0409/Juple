using System.Diagnostics;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;

namespace Juple.Api.Diagnostics;

/// <summary>
/// One line per FAILED request (status 400 and above) so a rise in refusals can be explained afterwards. Only server-defined facts
/// are written: method, route TEMPLATE (never the path - it can hold share tokens), status, the service's own error code, duration,
/// trace id and time. Never a user, header, body, query, URL or exception message. 4xx are expected refusals (Information); 5xx are
/// faults (Error). Successful requests log nothing, and each (status, route, code) is capped per minute to bound the cost.
/// </summary>
public sealed partial class RequestFailureLogMiddleware(RequestDelegate next, RequestFailureLogThrottle throttle, TimeProvider clock, ILoggerFactory loggers)
{
    public const string CategoryName = "Juple.Api.RequestFailures";
    private const string ErrorCodeItem = "juple.errorCode";
    private readonly ILogger logger = loggers.CreateLogger(CategoryName);

    public async Task InvokeAsync(HttpContext context)
    {
        var started = clock.GetTimestamp();
        try
        {
            await next(context);
        }
        catch (Exception) when (!context.RequestAborted.IsCancellationRequested)
        {
            Write(context, StatusCodes.Status500InternalServerError, "unhandledException", started);
            throw;
        }

        if (context.Response.StatusCode >= StatusCodes.Status400BadRequest)
        {
            Write(context, context.Response.StatusCode, context.Items[ErrorCodeItem] as string, started);
        }
    }

    /// <summary>Keeps a problem's stable code for the log line. Anything that is not a short plain identifier is dropped.</summary>
    public static void RememberErrorCode(HttpContext context, object? value)
    {
        if (value is ProblemDetails problem
            && problem.Extensions.TryGetValue("code", out var raw)
            && raw is string code
            && CodePattern().IsMatch(code))
        {
            context.Items[ErrorCodeItem] = code;
        }
    }

    [GeneratedRegex("^[A-Za-z][A-Za-z0-9_.]{0,63}$")]
    private static partial Regex CodePattern();

    private void Write(HttpContext context, int status, string? code, long started)
    {
        var route = (context.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText ?? "(unmatched)";
        var method = HttpMethods.GetCanonicalizedValue(context.Request.Method);
        if (method.Length > 7)
        {
            method = "OTHER";
        }

        var now = clock.GetUtcNow();
        if (!throttle.TryAcquire($"{status}|{method}|{route}|{code}", now, out var suppressed))
        {
            return;
        }

        logger.Log(
            status >= StatusCodes.Status500InternalServerError ? LogLevel.Error : LogLevel.Information,
            "Request failed Method={Method} Route={Route} Status={Status} Code={Code} DurationMs={DurationMs} TraceId={TraceId} AtUtc={AtUtc:O} Suppressed={Suppressed}",
            method,
            route,
            status,
            code ?? "-",
            (long)clock.GetElapsedTime(started).TotalMilliseconds,
            Activity.Current?.TraceId.ToString() ?? context.TraceIdentifier,
            now,
            suppressed);
    }
}

/// <summary>
/// At most <see cref="PerMinute"/> lines per key per minute (per replica); the next line says how many were left out. The keys are
/// server-defined combinations, so the table stays small; it is still bounded.
/// </summary>
public sealed class RequestFailureLogThrottle
{
    public const int PerMinute = 10;
    private const int MaxKeys = 2_000;
    private readonly Dictionary<string, (long Minute, int Count, int Suppressed)> windows = new(StringComparer.Ordinal);

    public bool TryAcquire(string key, DateTimeOffset now, out int suppressed)
    {
        var minute = now.ToUnixTimeSeconds() / 60;
        lock (windows)
        {
            if (windows.Count >= MaxKeys && !windows.ContainsKey(key))
            {
                windows.Clear();
            }

            windows.TryGetValue(key, out var window);
            if (window.Minute != minute)
            {
                window = (minute, 0, window.Suppressed);
            }

            if (window.Count >= PerMinute)
            {
                windows[key] = (window.Minute, window.Count, window.Suppressed + 1);
                suppressed = 0;
                return false;
            }

            suppressed = window.Suppressed;
            windows[key] = (minute, window.Count + 1, 0);
            return true;
        }
    }
}

/// <summary>Runs even when another filter (Terms, subscription, restriction) answered instead of the action.</summary>
public sealed class ErrorCodeCaptureFilter : IAlwaysRunResultFilter
{
    public void OnResultExecuting(ResultExecutingContext context)
    {
        if (context.Result is ObjectResult result)
        {
            RequestFailureLogMiddleware.RememberErrorCode(context.HttpContext, result.Value);
        }
    }

    public void OnResultExecuted(ResultExecutedContext context)
    {
    }
}
