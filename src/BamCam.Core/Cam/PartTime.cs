using BamCam.Core.Model;

namespace BamCam.Core.Cam;

/// <summary>Estimated machining time of a part: its operations with a toolpath, each as often as the part is nested.</summary>
/// <param name="Seconds">Of all copies together.</param>
public readonly record struct PartTime(Part Part, int Operations, int Copies, double Seconds)
{
    /// <summary>The times of the parts <paramref name="operations"/> belong to, in the order of the drawing.</summary>
    public static List<PartTime> Of(CadDocument doc, IEnumerable<MachineOp> operations, IReadOnlyDictionary<MachineOp, Toolpath> toolpaths)
    {
        var wanted = operations.ToHashSet();
        var result = new List<PartTime>();
        foreach (var part in doc.Parts)
        {
            var ops = part.Operations.Where(o => wanted.Contains(o) && toolpaths.ContainsKey(o)).ToList();
            if (ops.Count == 0) continue;
            var copies = part.Nesting.NestMethod != NestMethod.None && part.NestingItems.Count > 0 ? part.NestingItems.Count : 1;
            result.Add(new PartTime(part, ops.Count, copies, copies * ops.Sum(o => toolpaths[o].EstimateSeconds(spindleSpeed: o.SpindleSpeed.Value))));
        }
        return result;
    }

    /// <summary>A time as hh:mm:ss, with more than 24 hours counted on.</summary>
    public static string Clock(double seconds)
    {
        var s = (long)Math.Max(0, seconds);
        return $"{s / 3600:00}:{s / 60 % 60:00}:{s % 60:00}";
    }
}
