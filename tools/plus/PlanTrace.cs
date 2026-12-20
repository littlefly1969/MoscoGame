using System.Diagnostics;
using System.Text.Json;
using MoscoGame.Cards;
using MoscoGame.Core;

namespace MoscoGame.Plus;

internal sealed class PlanFailure(string reason, string message, string? code = null, int? httpStatus = null)
    : InvalidOperationException(message)
{
    internal int? HttpStatus { get; } = httpStatus;
    internal string Reason { get; } = reason;
    internal QuizIssue? QuizIssue { get; init; }
    internal GuillotineIssue? GuillotineIssue { get; init; }
    internal string? Code { get; } = PlanReport.KnownCode(code);
}

// One trace per operation. Stopwatch avoids jumps if the wall clock changes.
internal sealed class PlanTrace
{
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private string stage = "setup";
    private long started;
    private long? generation;
    private long? review;
    internal string Model { get; set; } = "";

    internal ReviewCounts? Counts { get; set; }
    internal string? ResponseModel { get; set; }
    internal string? Effort { get; set; }

    internal void Begin(string next)
    {
        var now = clock.ElapsedMilliseconds;
        if (stage == "generate") generation = now - started;
        if (stage == "review") review = now - started;
        started = now;
        stage = next;
    }

    internal PlanReport Finish(Exception? error = null)
    {
        var phase = stage;
        Begin("done");
        var http = error as OpenAiPlan.OpenAiHttpException;
        var code = PlanReport.KnownCode(http?.Code ?? (error as PlanFailure)?.Code);
        var status = http == null ? (error as PlanFailure)?.HttpStatus : (int)http.Status;
        var reason = error switch
        {
            null => "ok",
            OpenAiPlan.RenewalRejected => "login",
            OperationCanceledException or TimeoutException => "timeout",
            OpenAiPlan.ReplyTooLarge => "size",
            PlanFailure failure => failure.Reason,
            OpenAiPlan.OpenAiHttpException when status == 429 => "quota",
            OpenAiPlan.OpenAiHttpException when status == 403 => "access",
            OpenAiPlan.OpenAiHttpException when status == 401 => "login",
            OpenAiPlan.OpenAiHttpException => "http",
            HttpRequestException or IOException => "network",
            JsonException => "json",
            InvalidOperationException or ArgumentException or FormatException when phase is "setup" or "validate" => "invalid",
            _ => "failed"
        };
        if (code is "subscription_sharing_usage_limit_exceeded" or "rate_limit_exceeded") reason = "quota";
        if (phase == "renew" && code is ("invalid_grant" or "invalid_refresh_token" or "token_expired" or
            "refresh_token_expired" or "refresh_token_invalidated" or "refresh_token_reused")) reason = "login";
        return new(Model, error == null ? "done" : phase, reason, generation, review, started, status, code)
        { Counts=Counts,ResponseModel=ResponseModel,Effort=Effort,QuizIssue = (error as PlanFailure)?.QuizIssue,
            GuillotineIssue = (error as PlanFailure)?.GuillotineIssue,
            Issue = (error as PersonValidationException)?.Issue, DrawingIssue = (error as SketchValidationException)?.Issue,
            WordIssue = (error as WordValidationException)?.Issue, CardIssue = (error as CardRuleException)?.Issue };
    }
}
