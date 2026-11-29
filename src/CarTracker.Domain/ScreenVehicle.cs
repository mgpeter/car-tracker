namespace CarTracker.Domain;

/// <summary>
/// The registration the owner has on screen while talking to the in-app assistant, if any. When a tool call
/// leaves out <c>vehicle</c>, <see cref="VehicleResolver"/> picks this car before the default one.
/// </summary>
/// <remarks>
/// <para>
/// The chat tells the model which car is on screen, but a tool call that omits the argument used to land on the
/// default car anyway: on cambelt.app a photo sent from a second car's chat was first offered to the default.
/// Resolving it here means the omitted argument means what the owner meant, for every chat tool.
/// </para>
/// <para>
/// Scoped and set once by the chat endpoints, like <c>WriteSurface</c>. `/mcp` never sets it, so an MCP client
/// still gets the default vehicle. The value comes from the client, so it is only a preference: it resolves
/// through the owner-filtered vehicles like any plate, and one that matches nothing is ignored.
/// </para>
/// </remarks>
public sealed class ScreenVehicle
{
    /// <summary>The registration on screen, or null when there is none.</summary>
    public string? Registration { get; private set; }

    /// <summary>Pins the car on screen for this scope. Blank means none.</summary>
    public void Set(string? registration) =>
        Registration = string.IsNullOrWhiteSpace(registration) ? null : registration.Trim();
}
