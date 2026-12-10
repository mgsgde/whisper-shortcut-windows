using System.Text.Json.Nodes;

namespace WhisperShortcut.Core;

/// <summary>
/// One function call the model asked for. <paramref name="Id"/> is always set (Gemini calls without an id get
/// "call_&lt;n&gt;" generated); <paramref name="Arguments"/> is a JSON object as text ("{}" when none).
/// </summary>
public sealed record ChatToolCall(string Id, string Name, string Arguments);

/// <summary>How a tool call ended.</summary>
public enum ChatToolOutcome
{
    /// <summary>The tool ran and returned a result.</summary>
    Ok,
    /// <summary>The tool failed or does not exist; the model gets the error text.</summary>
    Failed,
    /// <summary>The user declined the call.</summary>
    Denied,
}

/// <summary>
/// The answer to one call. <paramref name="Content"/> is JSON text sent back to the model. <paramref name="Label"/> is the
/// German one-liner the transcript shows (e.g. "Einstellungen gelesen"); null means the tool name.
/// </summary>
public sealed record ChatToolResult(string CallId, string Name, string Content, ChatToolOutcome Outcome = ChatToolOutcome.Ok, string? Label = null);

/// <summary>A tool the model may call. <paramref name="Parameters"/> is a JSON-schema object {type:"object", properties, required?}.</summary>
public sealed record ChatToolDeclaration(string Name, string Description, JsonObject Parameters);

/// <summary>
/// Tools for one chat turn. <see cref="RunAsync"/> never throws for tool failures (it returns a
/// <see cref="ChatToolOutcome.Failed"/> result); it throws only <see cref="OperationCanceledException"/>.
/// </summary>
public interface IChatToolbox
{
    /// <summary>The tools the model may call in this turn.</summary>
    IReadOnlyList<ChatToolDeclaration> Declarations { get; }

    /// <summary>Runs one call and returns its result.</summary>
    Task<ChatToolResult> RunAsync(ChatToolCall call, CancellationToken ct);
}
