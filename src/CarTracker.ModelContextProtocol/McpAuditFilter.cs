using System.Text.Json;
using CarTracker.Domain.Writes;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace CarTracker.ModelContextProtocol;

/// <summary>
/// A call-tool filter that records every successful write-tool call to the audit trail (README §5.1), keyed to
/// the token that made it, and every call to an audited read such as <c>offer_to_file</c>. Other reads are not
/// listed here: they are counted on the token by the auth handler. One filter, so no tool carries audit plumbing.
/// </summary>
/// <remarks>
/// The list of write tools used to live here as a private field. It moved to <see cref="McpToolClassification"/>
/// when the in-app chat needed the same answer for a different reason (which calls suspend for confirmation),
/// because two copies of it would have let a tool be audited on one surface and unconfirmed on the other.
/// </remarks>
internal static class McpAuditFilter
{
    public static McpRequestFilter<CallToolRequestParams, CallToolResult> Filter =>
        next => async (context, cancellationToken) =>
        {
            var result = await next(context, cancellationToken);
            await RecordAsync(context.Params, result, context.Services, cancellationToken);
            return result;
        };

    /// <summary>
    /// Records one successful call when its tool is a write or an audited read
    /// (<see cref="McpToolClassification.AuditedReadToolNames"/>). Every other read is only counted on the token.
    /// </summary>
    internal static async Task RecordAsync(
        CallToolRequestParams? call, CallToolResult result, IServiceProvider? services, CancellationToken cancellationToken)
    {
        try
        {
            var tool = call?.Name;
            if (tool is null || result is { IsError: true }) return;

            var isWrite = McpToolClassification.IsWrite(tool);
            if (!isWrite && !McpToolClassification.IsAuditedRead(tool)) return;
            if (services?.GetService<IAssistantAudit>() is not { } audit) return;

            var summary = call?.Arguments is { Count: > 0 } args ? JsonSerializer.Serialize(args) : tool;
            if (isWrite) await audit.RecordWriteAsync(tool, vehicleId: null, summary, cancellationToken);
            else await audit.RecordAuditedReadAsync(tool, vehicleId: null, summary, cancellationToken);
        }
        catch
        {
            // Audit must never break a tool call: a write that succeeded is not undone by a failed log.
        }
    }
}
