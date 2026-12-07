namespace LMSView;

public static class GradeCalculator
{
    public sealed record Result(double? Total, Dictionary<int, double?> Groups);

    public static Result Compute(IEnumerable<AssignmentGroup> groups, bool weighted, IReadOnlyDictionary<int, double> overrides)
    {
        var groupPct = new Dictionary<int, double?>();
        double earnedAll = 0, possibleAll = 0, weightedSum = 0, weightUsed = 0;

        foreach (var g in groups)
        {
            double earned = 0, possible = 0;
            foreach (var a in g.Assignments ?? new())
            {
                if (a.OmitFromFinalGrade == true || a.Submission?.Excused == true || a.PointsPossible is not { } pts || pts <= 0) continue;
                double? real = a.Submission?.WorkflowState == "graded" ? a.Submission?.Score : null;
                double? score = overrides.TryGetValue(a.Id, out var o) ? o : real;
                if (score is not { } s) continue;
                earned += s;
                possible += pts;
            }
            double? pct = possible > 0 ? earned / possible * 100 : null;
            groupPct[g.Id] = pct;
            earnedAll += earned;
            possibleAll += possible;
            if (pct is { } p && g.GroupWeight is { } w && w > 0)
            {
                weightedSum += p * w;
                weightUsed += w;
            }
        }
        double? total = weighted
            ? (weightUsed > 0 ? weightedSum / weightUsed : null)
            : (possibleAll > 0 ? earnedAll / possibleAll * 100 : null);
        return new Result(total, groupPct);
    }

    public static double? GroupPercent(this Result r, int groupId) => r.Groups.TryGetValue(groupId, out var v) ? v : null;
}
