using System.Text.Json;
using OpenCvSharp;

namespace TrafficCounter.Vision;

public enum DriftStatus : byte
{
    /// <summary>Too few matching features (night, fog, occluded zones) – no statement possible.</summary>
    Unreliable = 0,
    Ok = 1,

    /// <summary>Small drift: counting still works, stage 2 will compensate it.</summary>
    Shifted = 2,

    /// <summary>Large movement: calibration no longer valid.</summary>
    Moved = 3,
}

/// <summary>Estimated camera movement relative to the calibration (ADR-0019).</summary>
public sealed record DriftMeasurement(
    DriftStatus Status,
    double DxPixels,
    double DyPixels,
    double RotationDegrees,
    double Scale,
    int Matches,
    double InlierRatio)
{
    public double ShiftPixels => Math.Sqrt((DxPixels * DxPixels) + (DyPixels * DyPixels));
}

/// <summary>ORB features of the static zones at calibration time. Contains no image (ADR-0005).</summary>
public sealed class DriftReference
{
    public int ImageWidth { get; set; }

    public int ImageHeight { get; set; }

    /// <summary>Static zones in pixels of the reference image.</summary>
    public List<int[]> Zones { get; set; } = [];

    /// <summary>Keypoint positions as x, y pairs.</summary>
    public List<float[]> Points { get; set; } = [];

    /// <summary>32-byte ORB descriptor per keypoint, Base64.</summary>
    public List<string> Descriptors { get; set; } = [];

    public void Save(string path) => File.WriteAllText(path, JsonSerializer.Serialize(this));

    public static DriftReference? Load(string path) =>
        File.Exists(path) ? JsonSerializer.Deserialize<DriftReference>(File.ReadAllText(path)) : null;

    /// <summary>Conventional location next to the site configuration: "site.json" → "site.drift.json".</summary>
    public static string PathFor(string siteConfigPath) => Path.ChangeExtension(siteConfigPath, ".drift.json");
}

public sealed class DriftSettings
{
    /// <summary>Shift (fraction of the image width) up to which the camera counts as unchanged.</summary>
    public double OkFraction { get; set; } = 0.004;

    /// <summary>Shift (fraction of the image width) from which the calibration counts as invalid.</summary>
    public double MovedFraction { get; set; } = 0.02;

    public double MovedRotationDegrees { get; set; } = 1.0;

    public int MinInliers { get; set; } = 12;

    public double MinInlierRatio { get; set; } = 0.25;

    /// <summary>
    /// Largest plausible scale change. A fixed camera cannot zoom; an estimate beyond this matched the wrong features,
    /// e.g. at dusk a scale near 0 with a "rotation" of 60–90°, and is unreliable rather than a movement.
    /// </summary>
    public double MaxScaleChange { get; set; } = 0.1;
}

/// <summary>
/// Compares ORB features in static zones (facades, poles, kerbs) with the calibration reference and estimates
/// shift, rotation and scale with RANSAC (ADR-0019).
/// </summary>
public static class DriftMonitor
{
    private const int Features = 1500;
    private const double RatioTest = 0.75;
    private const int FollowFeatures = 12000; // the search area is larger than the zones; the reference features must be among them
    private const int MaxDescriptorDistance = 70; // of 256 bits
    private const int CandidatesPerFeature = 4;
    private const int VoteCell = 4; // pixels of movement per cell
    private const int VoteTolerance = 12; // pixels a feature may move differently from most: the camera also rolls, the lens distorts

    public static DriftReference CreateReference(Mat image, IEnumerable<Rect> zones)
    {
        List<Rect> zoneList = [.. zones];
        using Mat gray = Gray(image);
        using Mat mask = Mask(gray.Size(), zoneList, grow: 0);
        (KeyPoint[] keypoints, Mat descriptors) = Detect(gray, mask);
        using (descriptors)
        {
            var reference = new DriftReference
            {
                ImageWidth = image.Width,
                ImageHeight = image.Height,
                Zones = [.. zoneList.Select(z => new[] { z.X, z.Y, z.Width, z.Height })],
            };
            byte[] all = [];
            if (!descriptors.Empty())
            {
                descriptors.GetArray(out all);
            }

            int size = descriptors.Empty() ? 0 : descriptors.Cols;
            for (int i = 0; i < keypoints.Length && size > 0; i++)
            {
                reference.Points.Add([keypoints[i].Pt.X, keypoints[i].Pt.Y]);
                reference.Descriptors.Add(Convert.ToBase64String(all, i * size, size));
            }

            return reference;
        }
    }

    /// <summary>
    /// Where the reference features are found again in the image: old and new position per feature, for following a
    /// camera movement with the camera model (ADR-0070). Other than <see cref="Measure"/> this does not ask each
    /// feature for its one clearly best counterpart in the whole image, which few features have among similar windows
    /// and bricks, least of all in other light. Each feature names its few most similar counterparts near its old
    /// position, as far as a camera on its mount can move it; the movement most features can agree on is taken, and
    /// each feature's counterpart closest to it. Wrong pairs are still among the result. Empty if image and
    /// reference do not fit together or no common movement stands out.
    /// </summary>
    public static IReadOnlyList<(Point2f From, Point2f To)> Matches(Mat image, DriftReference reference, DriftSettings? settings = null)
    {
        settings ??= new DriftSettings();
        if (reference.Points.Count == 0 || image.Width != reference.ImageWidth || image.Height != reference.ImageHeight)
        {
            return [];
        }

        using Mat gray = Gray(image);
        List<Rect> zones = [.. reference.Zones.Select(z => new Rect(z[0], z[1], z[2], z[3]))];
        int reach = (int)Math.Ceiling(settings.MovedFraction * image.Width * 2);
        using Mat mask = Mask(gray.Size(), zones, reach);
        (KeyPoint[] keypoints, Mat descriptors) = Detect(gray, mask, FollowFeatures);
        using (descriptors)
        {
            if (keypoints.Length == 0 || descriptors.Empty())
            {
                return [];
            }

            descriptors.GetArray(out byte[] found);
            int size = descriptors.Cols;

            // Per feature its most similar counterparts within reach.
            var candidates = new List<(int Keypoint, int Distance)>[reference.Points.Count];
            for (int i = 0; i < reference.Points.Count; i++)
            {
                byte[] wanted = Convert.FromBase64String(reference.Descriptors[i]);
                float x = reference.Points[i][0], y = reference.Points[i][1];
                List<(int Keypoint, int Distance)> near = [];
                for (int k = 0; k < keypoints.Length; k++)
                {
                    Point2f at = keypoints[k].Pt;
                    if (Math.Abs(at.X - x) <= reach && Math.Abs(at.Y - y) <= reach)
                    {
                        int distance = Hamming(wanted, found, k * size, size);
                        if (distance <= MaxDescriptorDistance)
                        {
                            near.Add((k, distance));
                        }
                    }
                }

                near.Sort((a, b) => a.Distance.CompareTo(b.Distance));
                candidates[i] = near.Count > CandidatesPerFeature ? near[..CandidatesPerFeature] : near;
            }

            // The movement most features can agree on: each feature votes once per cell of the movement it could have made.
            int cells = ((2 * reach) / VoteCell) + 1;
            var votes = new int[cells, cells];
            for (int i = 0; i < candidates.Length; i++)
            {
                HashSet<(int, int)> voted = [];
                foreach ((int keypoint, int _) in candidates[i])
                {
                    (int cx, int cy) = Cell(keypoints[keypoint].Pt, reference.Points[i], reach);
                    if (voted.Add((cx, cy)))
                    {
                        votes[cx, cy]++;
                    }
                }
            }

            (int bestX, int bestY, int bestVotes, int total) = (0, 0, 0, 0);
            for (int cx = 0; cx < cells; cx++)
            {
                for (int cy = 0; cy < cells; cy++)
                {
                    int sum = 0;
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        for (int dy = -1; dy <= 1; dy++)
                        {
                            if (cx + dx >= 0 && cx + dx < cells && cy + dy >= 0 && cy + dy < cells)
                            {
                                sum += votes[cx + dx, cy + dy];
                            }
                        }
                    }

                    total += votes[cx, cy];
                    if (sum > bestVotes)
                    {
                        (bestX, bestY, bestVotes) = (cx, cy, sum);
                    }
                }
            }

            // Votes spread evenly put about nine cells' share into the best neighbourhood; a movement must stand out of that.
            double chance = 9.0 * total / (cells * cells);
            if (bestVotes < settings.MinInliers || bestVotes < 4 * chance)
            {
                return [];
            }

            double moveX = (bestX * VoteCell) - reach + (VoteCell / 2.0), moveY = (bestY * VoteCell) - reach + (VoteCell / 2.0);
            List<(Point2f From, Point2f To)> matches = [];
            for (int i = 0; i < candidates.Length; i++)
            {
                var from = new Point2f(reference.Points[i][0], reference.Points[i][1]);
                foreach ((int keypoint, int _) in candidates[i])
                {
                    Point2f to = keypoints[keypoint].Pt;
                    if (Math.Abs(to.X - from.X - moveX) <= VoteTolerance && Math.Abs(to.Y - from.Y - moveY) <= VoteTolerance)
                    {
                        matches.Add((from, to));
                        break; // the most similar one that fits the movement
                    }
                }
            }

            return matches;
        }
    }

    private static (int X, int Y) Cell(Point2f to, float[] from, int reach) =>
        ((int)((to.X - from[0] + reach) / VoteCell), (int)((to.Y - from[1] + reach) / VoteCell));

    private static int Hamming(byte[] a, byte[] b, int offset, int length)
    {
        int distance = 0;
        for (int i = 0; i < length; i++)
        {
            distance += System.Numerics.BitOperations.PopCount((uint)(a[i] ^ b[offset + i]));
        }

        return distance;
    }

    public static DriftMeasurement Measure(Mat image, DriftReference reference, DriftSettings? settings = null)
    {
        settings ??= new DriftSettings();
        if (!TryMatch(image, reference, settings, out Point2f[] from, out Point2f[] to, out int found))
        {
            return new DriftMeasurement(DriftStatus.Unreliable, 0, 0, 0, 1, found, 0);
        }

        using var inliers = new Mat();
        using Mat? transform = Cv2.EstimateAffinePartial2D(
            InputArray.Create(from), InputArray.Create(to), inliers, RobustEstimationAlgorithms.RANSAC, ransacReprojThreshold: 3);
        int inlierCount = inliers.Empty() ? 0 : Cv2.CountNonZero(inliers);
        double inlierRatio = (double)inlierCount / from.Length;
        if (transform is null || transform.Empty() || inlierCount < settings.MinInliers || inlierRatio < settings.MinInlierRatio)
        {
            return new DriftMeasurement(DriftStatus.Unreliable, 0, 0, 0, 1, from.Length, inlierRatio);
        }

        double a = transform.At<double>(0, 0);
        double b = transform.At<double>(1, 0);
        double dx = transform.At<double>(0, 2);
        double dy = transform.At<double>(1, 2);
        double scale = Math.Sqrt((a * a) + (b * b));
        double rotation = Math.Atan2(b, a) * 180 / Math.PI;
        if (Math.Abs(scale - 1) > settings.MaxScaleChange)
        {
            return new DriftMeasurement(DriftStatus.Unreliable, 0, 0, 0, scale, from.Length, inlierRatio);
        }

        // Movement of the image centre captures rotation and scale around it, too.
        double cx = image.Width / 2.0;
        double cy = image.Height / 2.0;
        double centreDx = ((a * cx) - (b * cy) + dx) - cx;
        double centreDy = ((b * cx) + (a * cy) + dy) - cy;
        double shift = Math.Sqrt((centreDx * centreDx) + (centreDy * centreDy));

        DriftStatus status = shift > settings.MovedFraction * image.Width || Math.Abs(rotation) > settings.MovedRotationDegrees
            ? DriftStatus.Moved
            : shift > settings.OkFraction * image.Width ? DriftStatus.Shifted : DriftStatus.Ok;
        return new DriftMeasurement(status, centreDx, centreDy, rotation, scale, from.Length, inlierRatio);
    }

    /// <summary>Matches the reference features in the image; <paramref name="found"/> is what was found if it is too little.</summary>
    private static bool TryMatch(Mat image, DriftReference reference, DriftSettings settings, out Point2f[] from, out Point2f[] to, out int found)
    {
        (from, to, found) = ([], [], 0);
        if (reference.Points.Count < settings.MinInliers || image.Width != reference.ImageWidth || image.Height != reference.ImageHeight)
        {
            return false;
        }

        using Mat gray = Gray(image);
        List<Rect> zones = [.. reference.Zones.Select(z => new Rect(z[0], z[1], z[2], z[3]))];
        int grow = (int)Math.Ceiling(settings.MovedFraction * image.Width * 2); // search a bit beyond the zones
        using Mat mask = Mask(gray.Size(), zones, grow);
        (KeyPoint[] keypoints, Mat descriptors) = Detect(gray, mask);
        using (descriptors)
        using (Mat referenceDescriptors = Descriptors(reference))
        {
            found = keypoints.Length;
            if (keypoints.Length < settings.MinInliers)
            {
                return false;
            }

            using var matcher = new BFMatcher(NormTypes.Hamming);
            DMatch[][] candidates = matcher.KnnMatch(referenceDescriptors, descriptors, k: 2);
            List<DMatch> good = [.. candidates.Where(c => c.Length == 2 && c[0].Distance < RatioTest * c[1].Distance).Select(c => c[0])];
            found = good.Count;
            if (good.Count < settings.MinInliers)
            {
                return false;
            }

            from = [.. good.Select(m => new Point2f(reference.Points[m.QueryIdx][0], reference.Points[m.QueryIdx][1]))];
            to = [.. good.Select(m => keypoints[m.TrainIdx].Pt)];
            return true;
        }
    }

    private static Mat Gray(Mat image)
    {
        var gray = new Mat();
        if (image.Channels() == 1)
        {
            image.CopyTo(gray);
        }
        else
        {
            Cv2.CvtColor(image, gray, ColorConversionCodes.BGR2GRAY);
        }

        return gray;
    }

    private static Mat Mask(Size size, IEnumerable<Rect> zones, int grow)
    {
        var mask = new Mat(size, MatType.CV_8UC1, Scalar.All(0));
        var bounds = new Rect(0, 0, size.Width, size.Height);
        foreach (Rect zone in zones)
        {
            Rect grown = new Rect(zone.X - grow, zone.Y - grow, zone.Width + (2 * grow), zone.Height + (2 * grow)) & bounds;
            mask[grown].SetTo(Scalar.All(255));
        }

        return mask;
    }

    private static (KeyPoint[] Keypoints, Mat Descriptors) Detect(Mat gray, Mat mask, int features = Features)
    {
        using var orb = ORB.Create(features);
        var descriptors = new Mat();
        orb.DetectAndCompute(gray, mask, out KeyPoint[] keypoints, descriptors);
        return (keypoints, descriptors);
    }

    private static Mat Descriptors(DriftReference reference)
    {
        byte[] all = [.. reference.Descriptors.SelectMany(Convert.FromBase64String)];
        var matrix = new Mat(reference.Descriptors.Count, all.Length / Math.Max(1, reference.Descriptors.Count), MatType.CV_8UC1);
        matrix.SetArray(all);
        return matrix;
    }
}
