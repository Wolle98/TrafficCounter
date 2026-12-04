using TrafficCounter.Core;

namespace TrafficCounter.Evaluation;

/// <summary>A passage reported by the counter, relative to the start of the reference video.</summary>
public sealed record DetectedPassage(
    TimeSpan Offset, TravelDirection Direction, VehicleClass Class, float? SpeedKmh = null, int Trailers = 0, float? MeanSpeedKmh = null);

/// <summary>
/// Trailers on the matched passages of videos whose hand count marks trailers (ADR-0064). A video without any trailer
/// mark is left out, since its trailers were not annotated.
/// </summary>
/// <param name="Videos">Videos with at least one trailer mark.</param>
/// <param name="Combinations">Matched passages annotated with at least one trailer.</param>
/// <param name="RightCount">Of these, counted with exactly the annotated number of trailers.</param>
/// <param name="NotSeen">Of these, counted without any trailer.</param>
/// <param name="Extra">Matched passages without a trailer that were counted with one.</param>
public sealed record TrailerScore(int Videos, int Combinations, int RightCount, int NotSeen, int Extra)
{
    public static readonly TrailerScore None = new(0, 0, 0, 0, 0);

    public static TrailerScore operator +(TrailerScore a, TrailerScore b) => new(
        a.Videos + b.Videos, a.Combinations + b.Combinations, a.RightCount + b.RightCount, a.NotSeen + b.NotSeen, a.Extra + b.Extra);
}

/// <summary>Classification of one class among matched passages: annotated with it, counted as it, and both.</summary>
public sealed record ClassScore(VehicleClass Class, int Truth, int Detected, int Correct)
{
    public double Recall => Truth == 0 ? 1 : (double)Correct / Truth;

    public double Precision => Detected == 0 ? 1 : (double)Correct / Detected;

    public double F1 => Truth + Detected == 0 ? 1 : 2.0 * Correct / (Truth + Detected);
}

public sealed record EvaluationResult(
    int TruthCount,
    int DetectedCount,
    int Matched,
    int DirectionErrors,
    int Missed,
    int Spurious,
    IReadOnlyDictionary<(VehicleClass Truth, VehicleClass Detected), int> ClassConfusion)
{
    /// <summary>Real passages without a counted counterpart, for inspecting the reasons.</summary>
    public IReadOnlyList<GroundTruthEntry> MissedEntries { get; init; } = [];

    /// <summary>Counted passages without a real counterpart.</summary>
    public IReadOnlyList<DetectedPassage> SpuriousPassages { get; init; } = [];

    /// <summary>Small vans counted as cars; they count as right (ADR-0055) and are only reported.</summary>
    public int ToleratedSmallVans { get; init; }

    /// <summary>Trailer counts of the matched passages; <see cref="TrailerScore.None"/> if the video marks no trailers.</summary>
    public TrailerScore Trailers { get; init; } = TrailerScore.None;

    /// <summary>Share of real passages that were counted (with the right direction).</summary>
    public double Recall => TruthCount == 0 ? 1 : (double)Matched / TruthCount;

    /// <summary>Share of counted passages that correspond to a real one (with the right direction).</summary>
    public double Precision => DetectedCount == 0 ? 1 : (double)Matched / DetectedCount;

    /// <summary>How close the total count is, ignoring timing: 1 - |detected - truth| / truth.</summary>
    public double CountAccuracy => TruthCount == 0 ? (DetectedCount == 0 ? 1 : 0) : Math.Max(0, 1 - (Math.Abs(DetectedCount - TruthCount) / (double)TruthCount));

    /// <summary>Share of matched passages (any direction) whose direction is correct – the stage 2 criterion.</summary>
    public double DirectionAccuracy => Matched + DirectionErrors == 0 ? 1 : (double)Matched / (Matched + DirectionErrors);

    /// <summary>
    /// Counting accuracy used for the acceptance criteria: correct passages relative to real plus extra ones,
    /// so both missed and spurious counts lower it.
    /// </summary>
    public double Accuracy => TruthCount + Spurious == 0 ? 1 : (double)Matched / (TruthCount + Spurious);

    /// <summary>
    /// Classification scores per annotated class over the matched passages (stage 3): how well the class of a
    /// counted vehicle is right, independent of whether it was counted at all. Unknown in the ground truth is left
    /// out; a vehicle counted as Unknown counts as wrong.
    /// </summary>
    public IReadOnlyList<ClassScore> ClassScores()
    {
        Dictionary<(VehicleClass Truth, VehicleClass Detected), int> known =
            ClassConfusion.Where(c => c.Key.Truth != VehicleClass.Unknown).ToDictionary(c => c.Key, c => c.Value);
        return
        [
            .. known.Keys.Select(k => k.Truth).Distinct().Order().Select(c => new ClassScore(
                c,
                known.Where(k => k.Key.Truth == c).Sum(k => k.Value),
                known.Where(k => k.Key.Detected == c).Sum(k => k.Value),
                known.GetValueOrDefault((c, c)))),
        ];
    }

    /// <summary>Mean F1 over the annotated classes, each class weighted equally (stage 3 acceptance); null without classes.</summary>
    public double? MacroF1 => ClassScores() is { Count: > 0 } scores ? scores.Average(s => s.F1) : null;

    /// <summary>Adds up several results, e.g. all videos of one category.</summary>
    public static EvaluationResult Combine(IEnumerable<EvaluationResult> results)
    {
        List<EvaluationResult> all = [.. results];
        Dictionary<(VehicleClass, VehicleClass), int> confusion = [];
        foreach (var pair in all.SelectMany(r => r.ClassConfusion))
        {
            confusion[pair.Key] = confusion.GetValueOrDefault(pair.Key) + pair.Value;
        }

        return new EvaluationResult(
            all.Sum(r => r.TruthCount),
            all.Sum(r => r.DetectedCount),
            all.Sum(r => r.Matched),
            all.Sum(r => r.DirectionErrors),
            all.Sum(r => r.Missed),
            all.Sum(r => r.Spurious),
            confusion)
        {
            MissedEntries = [.. all.SelectMany(r => r.MissedEntries)],
            SpuriousPassages = [.. all.SelectMany(r => r.SpuriousPassages)],
            ToleratedSmallVans = all.Sum(r => r.ToleratedSmallVans),
            Trailers = all.Aggregate(TrailerScore.None, (sum, r) => sum + r.Trailers),
        };
    }
}

/// <summary>
/// Matches detected passages to ground truth within a time tolerance. Pairs are assigned greedily by smallest
/// time difference, same-direction pairs first; a pair with the wrong direction counts as a direction error.
/// </summary>
public static class CountEvaluator
{
    /// <summary>
    /// Tolerance for trucks, buses and agricultural or construction vehicles in the ground truth. The hand count marks
    /// the front, the counter the centre of the box, which on an articulated lorry crosses several seconds later.
    /// </summary>
    public static readonly TimeSpan LongVehicleTolerance = TimeSpan.FromSeconds(5);

    public static TimeSpan ToleranceFor(GroundTruthEntry entry, TimeSpan tolerance) =>
        entry.Class is VehicleClass.Truck or VehicleClass.Bus or VehicleClass.Agricultural && LongVehicleTolerance > tolerance
            ? LongVehicleTolerance
            : tolerance;

    public static EvaluationResult Evaluate(
        IReadOnlyList<GroundTruthEntry> truth,
        Func<ImageMotion, TravelDirection> toDirection,
        IReadOnlyList<DetectedPassage> detected,
        TimeSpan tolerance)
    {
        bool[] truthUsed = new bool[truth.Count];
        bool[] detectedUsed = new bool[detected.Count];
        Dictionary<(VehicleClass, VehicleClass), int> confusion = [];
        int matched = 0;
        int directionErrors = 0;
        int toleratedSmallVans = 0;
        bool trailersAnnotated = truth.Any(t => t.Trailers > 0);
        (int combinations, int rightCount, int notSeen, int extra) trailers = default;

        foreach (bool sameDirection in new[] { true, false })
        {
            var candidates =
                from t in Enumerable.Range(0, truth.Count)
                from d in Enumerable.Range(0, detected.Count)
                let difference = (truth[t].Offset - detected[d].Offset).Duration()
                where difference <= ToleranceFor(truth[t], tolerance) && (toDirection(truth[t].Motion) == detected[d].Direction) == sameDirection
                orderby difference
                select (t, d);

            foreach ((int t, int d) in candidates.ToList())
            {
                if (truthUsed[t] || detectedUsed[d])
                {
                    continue;
                }

                truthUsed[t] = detectedUsed[d] = true;
                if (!sameDirection)
                {
                    directionErrors++;
                    continue;
                }

                matched++;
                if (truth[t].Class is VehicleClass truthClass)
                {
                    bool tolerated = truth[t].SmallVan && detected[d].Class == VehicleClass.Car;
                    toleratedSmallVans += tolerated ? 1 : 0;
                    var key = (truthClass, tolerated ? truthClass : detected[d].Class);
                    confusion[key] = confusion.GetValueOrDefault(key) + 1;
                }

                if (trailersAnnotated)
                {
                    int annotated = truth[t].Trailers;
                    int counted = detected[d].Trailers;
                    trailers.combinations += annotated > 0 ? 1 : 0;
                    trailers.rightCount += annotated > 0 && counted == annotated ? 1 : 0;
                    trailers.notSeen += annotated > 0 && counted == 0 ? 1 : 0;
                    trailers.extra += annotated == 0 && counted > 0 ? 1 : 0;
                }
            }
        }

        int missed = truthUsed.Count(used => !used);
        int spurious = detectedUsed.Count(used => !used);
        return new EvaluationResult(truth.Count, detected.Count, matched, directionErrors, missed, spurious, confusion)
        {
            MissedEntries = [.. truth.Where((_, i) => !truthUsed[i])],
            SpuriousPassages = [.. detected.Where((_, i) => !detectedUsed[i])],
            ToleratedSmallVans = toleratedSmallVans,
            Trailers = trailersAnnotated
                ? new TrailerScore(1, trailers.combinations, trailers.rightCount, trailers.notSeen, trailers.extra)
                : TrailerScore.None,
        };
    }
}
