using System.Globalization;
using System.Reflection;
using Dalamud.Plugin.Services;
using DalamudMCP.Protocol;
using Manifold;
using MemoryPack;

namespace DalamudMCP.Plugin.Operations;

[Operation("combat.gauge", Description = "Reads scalar and enum/array properties exposed by Dalamud's typed gauge for the current job. Unsupported gauges and properties are reported explicitly.", Summary = "Reads the current job gauge.")]
[CliCommand("combat", "gauge")]
[McpTool("get_job_gauge")]
public sealed partial class JobGaugeOperation(IFramework framework, IObjectTable objects, IJobGauges gauges)
    : IOperation<JobGaugeOperation.Request, JobGaugeSnapshot>
{
    public async ValueTask<JobGaugeSnapshot> ExecuteAsync(Request request, OperationContext context) =>
        await framework.RunOnFrameworkThread(() => { context.CancellationToken.ThrowIfCancellationRequested(); return Read(); }).ConfigureAwait(false);
    private JobGaugeSnapshot Read()
    {
        var player = objects.LocalPlayer;
        if (player is null) return new(0, null, [], ["player_unavailable"]);
        string abbreviation = player.ClassJob.Value.Abbreviation.ToString().ToUpperInvariant();
        Type? type = typeof(IJobGauges).Assembly.GetType($"Dalamud.Game.ClientState.JobGauge.Types.{abbreviation}Gauge");
        if (type is null) return new(player.ClassJob.RowId, abbreviation, [], ["typed_gauge_unavailable"]);
        object? gauge = typeof(IJobGauges).GetMethod("Get")!.MakeGenericMethod(type).Invoke(gauges, null);
        List<GaugeValue> fields = [];
        List<string> unavailable = [];
        foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
        {
            if (property.GetIndexParameters().Length != 0) continue;
            Type valueType = property.PropertyType.IsArray ? property.PropertyType.GetElementType()! : property.PropertyType;
            if (!(valueType.IsPrimitive || valueType.IsEnum) || valueType == typeof(nint) || valueType == typeof(nuint))
            {
                unavailable.Add(property.Name);
                continue;
            }
            try
            {
                object? value = property.GetValue(gauge);
                string text = value is Array array
                    ? string.Join(",", array.Cast<object>().Select(item => Convert.ToString(item, CultureInfo.InvariantCulture)))
                    : Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty;
                fields.Add(new(property.Name, text));
            }
            catch (TargetInvocationException) { unavailable.Add(property.Name); }
        }
        return new(player.ClassJob.RowId, abbreviation, fields.ToArray(), unavailable.ToArray());
    }
    [MemoryPackable, ProtocolOperation("combat.gauge")]
    public sealed partial record Request;
}
[MemoryPackable]
public sealed partial record GaugeValue(string Name, string Value);
[MemoryPackable]
public sealed partial record JobGaugeSnapshot(uint ClassJobId, string? Job, GaugeValue[] Values, string[] Unavailable);
