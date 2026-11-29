using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CarTracker.Domain;

public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Registers the shared brain. Call from both the web API and the MCP host — the same instance of the
    /// same logic, which is the point of README §4.
    /// </summary>
    public static IServiceCollection AddCarTrackerDomain(this IServiceCollection services)
    {
        services.AddScoped<IVehicleMetricsLoader, VehicleMetricsLoader>();
        services.AddScoped<IDerivedMetricsService, DerivedMetricsService>();
        // Resolves an MCP tool's optional vehicle arg (registration or id) to a vehicle, default-first (DEC-007).
        services.AddScoped<VehicleResolver>();
        // The car on screen in the in-app chat; VehicleResolver prefers it for an omitted vehicle. Unset on /mcp.
        services.AddScoped<ScreenVehicle>();
        services.AddScoped<VehicleFactory>();
        // The fourth expense mirror: the car itself. Create and edit both go through it, so the purchase price
        // cannot be a stored number that reaches no figure.
        services.AddScoped<Vehicles.VehiclePurchaseMirror>();
        // A fill is never one row: the entry, its odometer reading, and its mirrored expense (§3.2).
        services.AddScoped<FuelEntryFactory>();
        services.AddScoped<ServiceRecordFactory>();
        // README §3.3: turn a done Workshop task into a service record through the factory.
        services.AddScoped<TaskPromoter>();
        services.AddScoped<ReferenceWriter>();
        // The edit/remove half of the reference lists — rename with cascade, guarded delete, re-home.
        services.AddScoped<ReferenceListEditor>();
        // The production caller AnomalyDetector never had. Every write path runs it.
        services.AddScoped<AnomalyScanner>();
        // Documents (README §3.9). The store is a singleton — it holds a root path and no state — while the
        // service is scoped like every other write path because it takes the DbContext.
        services.AddScoped<Documents.DocumentService>();
        // The deployment's public origin, for offer_to_file's link. A blank default so the tools and their
        // tests resolve it with no configuration (path-only links); the WebApi registers the bound App section
        // after this, and the last registration is the one resolved.
        services.TryAddSingleton(new AppOptions());
        services.AddScoped<Clock>();

        // What this account may spend, on the three surfaces that cost money or somebody else's quota. Scoped
        // because it reads ICurrentUserAccessor, and one instance per request is also what makes its cached
        // answer safe: the plan cannot change while a request is running.
        services.AddScoped<Accounts.IAccountEntitlements, Accounts.AccountEntitlements>();
        // The DVLA half of that, plus its ledger. The other two allowances need no service - the chat's rides
        // on ChatBudget and the documents' is a COUNT(*) inside DocumentService.
        services.AddScoped<Lookup.VehicleLookupQuota>();
        // The operator surface's reader (DEC-023). Scoped like its neighbours, and injected only by
        // AdminEndpoints - it is the one type allowed to read across owners, so who resolves it matters.
        services.AddScoped<Admin.AdminReadService>();

        // Shared application services — the read + add paths the REST endpoints and the MCP tools both call, so
        // a screen's list projection and its write invariants live in one place (spec §5, DEC-014).
        services.AddScoped<Expenses.ExpenseService>();
        services.AddScoped<Logs.LogQueryService>();
        services.AddScoped<Logs.LogWriteService>();
        services.AddScoped<Logs.TaskService>();
        services.AddScoped<Logs.IssueService>();
        services.AddScoped<Logs.CheckService>();
        services.AddScoped<Vehicles.VehicleUpdateService>();
        // Destroying one car and everything under it. In the domain rather than its endpoint for the
        // reason account deletion is: an endpoint is the one place here with no test project behind it.
        services.AddScoped<Vehicles.VehicleDeletionService>();

        // The account itself (UK GDPR Art. 15/17/20) — what an owner may take away and what they may destroy.
        // Both live in the domain rather than in their endpoints because an endpoint has no test project behind
        // it, and these are the two operations where "it looked right" is not good enough.
        services.AddScoped<Accounts.AccountDeletionService>();
        services.AddScoped<Accounts.AccountExportService>();

        // The export's other half. The writer is separate from the service because one of them decides and the
        // other inserts, and the deciding half is the one with every refusal in it.
        services.AddScoped<Accounts.Import.AccountImportService>();
        services.AddScoped<Accounts.Import.ImportWriter>();
        // Singleton over IMemoryCache, like the chat's PendingWriteStore: it holds one dictionary and the
        // entries are owner-keyed, so a scoped instance would be a new wrapper around the same cache each
        // request and nothing else. AddMemoryCache is TryAdd-based, so calling it here as well as in the
        // chat's registration is one cache rather than two - and the import must not depend on the chat
        // being configured, since one of them is switched off by an absent API key and the other is not.
        services.AddMemoryCache();
        services.AddSingleton<Accounts.Import.PendingImportStore>();

        // The audit sink defaults to a no-op (tests, non-MCP callers); the WebApi host replaces it with the real
        // one that attributes a write to the token that made it.
        services.AddScoped<Writes.IAssistantAudit, Writes.NullAssistantAudit>();

        // Which surface is calling the shared tools. Scoped and defaulting to Mcp, so /mcp behaves exactly as it
        // did when the tools held a const; the in-app chat pins Chat on its own scope before invoking anything.
        // Resolved from here rather than passed by the model — see WriteSurface.
        services.AddScoped<Writes.WriteSurface>();

        // Reminders: the dispatcher reads the shared brain and fans out to whatever channels are registered.
        // The channels themselves (the in-app badge now, email/push later) are registered by the host.
        services.AddScoped<Reminders.ReminderDispatcher>();

        return services;
    }
}
