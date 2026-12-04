namespace TrafficCounter.Counting.Tests;

/// <summary>The camera model follows a camera that was turned on its mount (ADR-0070).</summary>
public class CameraRefitTests
{
    private static readonly double Tilt = 25 * Math.PI / 180;

    private static readonly CameraModel Camera = new CameraModel(
        1920, 1080, Focal: 1000, PrincipalX: 960, PrincipalY: 540, K1: -0.2, DistortionScale: 960,
        Rotation: [(Math.PI / 2) + Tilt, 0, 0], Center: [0, 0, 5], Ground: [0, 0, 0],
        RoadOrigin: [0, 16], RoadAxis: [1, 0], AcrossAxis: [0, -1]).ForFrame(1920, 1080);

    /// <summary>The camera turned by about half a degree: the image moves by some ten pixels.</summary>
    private static readonly CameraModel Turned =
        Camera.WithRotation([Camera.Rotation[0] + 0.006, Camera.Rotation[1] - 0.008, Camera.Rotation[2] + 0.004]);

    /// <summary>Where a scene point seen at this pixel by <paramref name="from"/> shows in <paramref name="to"/>.</summary>
    private static (double X, double Y) Moved(CameraModel from, CameraModel to, double x, double y)
    {
        (double dx, double dy, double dz) = from.Direction(x, y);
        return to.Project(to.Center[0] + (dx * 500), to.Center[1] + (dy * 500), to.Center[2] + (dz * 500))!.Value;
    }

    private static List<PointPair> Pairs(CameraModel to, double noise = 0, int wrong = 0, int seed = 3)
    {
        var random = new Random(seed);
        List<PointPair> pairs = [];
        for (int x = 150; x <= 1750; x += 100)
        {
            for (int y = 120; y <= 480; y += 60)
            {
                (double tx, double ty) = Moved(Camera, to, x, y);
                pairs.Add(new PointPair(x, y, tx + (noise * ((random.NextDouble() * 2) - 1)), ty + (noise * ((random.NextDouble() * 2) - 1))));
            }
        }

        for (int i = 0; i < wrong; i++)
        {
            pairs.Add(new PointPair(random.Next(100, 1800), random.Next(100, 500), random.Next(100, 1800), random.Next(100, 500)));
        }

        return pairs;
    }

    private static double WorstError(CameraModel fitted, CameraModel truth)
    {
        double worst = 0;
        foreach ((double x, double y) in new[] { (60.0, 60.0), (960, 540), (1860, 1000), (300, 900), (1700, 200) })
        {
            (double ex, double ey) = Moved(Camera, truth, x, y);
            (double fx, double fy) = Moved(Camera, fitted, x, y);
            worst = Math.Max(worst, Math.Sqrt(((ex - fx) * (ex - fx)) + ((ey - fy) * (ey - fy))));
        }

        return worst;
    }

    [Fact]
    public void Turned_camera_is_followed()
    {
        CameraRefit refit = CameraRefitter.Rotation(Camera, Pairs(Turned));

        Assert.True(refit.Succeeded, refit.Failure);
        Assert.True(refit.RmsBefore > 5, $"before {refit.RmsBefore}");
        Assert.True(refit.RmsAfter < 0.01, $"after {refit.RmsAfter}");
        Assert.True(WorstError(refit.Model!, Turned) < 0.01);
        Assert.InRange(refit.AngleDegrees, 0.3, 0.8);
        Assert.Equal(refit.Pairs, refit.Inliers);
    }

    [Fact]
    public void Road_positions_are_right_again_after_following()
    {
        (double wx, double wy, double wz) = Camera.OnRoad(5, 2);
        (double x, double y) = Turned.Project(wx, wy, wz)!.Value;
        (double staleAlong, double staleAcross) = Camera.ToRoad(x, y);

        CameraRefit refit = CameraRefitter.Rotation(Camera, Pairs(Turned));
        (double along, double across) = refit.Model!.ToRoad(x, y);

        Assert.True(Math.Abs(staleAlong - 5) + Math.Abs(staleAcross - 2) > 0.05, "the stale model should be visibly off");
        Assert.Equal(5, along, 2);
        Assert.Equal(2, across, 2);
    }

    [Fact]
    public void Wrong_matches_and_noise_are_sorted_out()
    {
        List<PointPair> pairs = Pairs(Turned, noise: 0.4, wrong: 80);

        CameraRefit refit = CameraRefitter.Rotation(Camera, pairs);

        Assert.True(refit.Succeeded, refit.Failure);
        Assert.InRange(refit.Inliers, pairs.Count - 80, pairs.Count - 70);
        Assert.True(WorstError(refit.Model!, Turned) < 0.3, $"worst {WorstError(refit.Model!, Turned)}");
        Assert.True(refit.RmsAfter < 0.5);
    }

    [Fact]
    public void Camera_that_did_not_move_keeps_its_orientation()
    {
        CameraRefit refit = CameraRefitter.Rotation(Camera, Pairs(Camera, noise: 0.3));

        Assert.True(refit.Succeeded, refit.Failure);
        Assert.True(refit.AngleDegrees < 0.01, $"angle {refit.AngleDegrees}");
        Assert.True(Math.Abs(refit.ShiftX) < 0.2 && Math.Abs(refit.ShiftY) < 0.2);
    }

    [Fact]
    public void Shift_at_the_image_centre_is_reported()
    {
        CameraRefit refit = CameraRefitter.Rotation(Camera, Pairs(Turned));
        (double x, double y) = Moved(Camera, Turned, 960, 540);

        Assert.Equal(x - 960, refit.ShiftX, 2);
        Assert.Equal(y - 540, refit.ShiftY, 2);
    }

    [Fact]
    public void Too_few_points_give_no_model()
    {
        CameraRefit refit = CameraRefitter.Rotation(Camera, [.. Pairs(Turned).Take(10)]);

        Assert.False(refit.Succeeded);
        Assert.Contains("10 matching points", refit.Failure);
    }

    [Fact]
    public void Points_without_a_common_rotation_give_no_model()
    {
        var random = new Random(5);
        List<PointPair> pairs = [.. Enumerable.Range(0, 120).Select(_ => new PointPair(
            random.Next(100, 1800), random.Next(100, 900), random.Next(100, 1800), random.Next(100, 900)))];

        CameraRefit refit = CameraRefitter.Rotation(Camera, pairs);

        Assert.False(refit.Succeeded);
        Assert.Contains("agree on one rotation", refit.Failure);
    }

    [Fact]
    public void Camera_that_changed_its_place_is_not_followed()
    {
        // Points on the road and on facades 4 to 40 m away, seen from a camera moved by 0.6 m: near points move
        // more than far ones, which no rotation explains.
        var moved = new CameraModel(
            1920, 1080, Camera.Focal, Camera.PrincipalX, Camera.PrincipalY, Camera.K1, Camera.DistortionScale,
            Camera.Rotation, [0.6, 0, 5], Camera.Ground, Camera.RoadOrigin, Camera.RoadAxis, Camera.AcrossAxis).ForFrame(1920, 1080);
        var random = new Random(9);
        List<PointPair> pairs = [];
        while (pairs.Count < 150)
        {
            double wx = (random.NextDouble() * 30) - 15, wy = 4 + (random.NextDouble() * 36), wz = random.NextDouble() * 6;
            if (Camera.Project(wx, wy, wz) is { } from && moved.Project(wx, wy, wz) is { } to
                && from.X is > 0 and < 1920 && from.Y is > 0 and < 1080)
            {
                pairs.Add(new PointPair(from.X, from.Y, to.X, to.Y));
            }
        }

        CameraRefit refit = CameraRefitter.Rotation(Camera, pairs);

        Assert.False(refit.Succeeded, $"{refit.Inliers} of {refit.Pairs} agree, {refit.RmsAfter:0.00} px, {refit.AngleDegrees:0.00} degrees");
    }

    [Fact]
    public void Model_without_frame_size_is_rejected() =>
        Assert.Throws<ArgumentException>(() => CameraRefitter.Rotation(Camera.ForFrame(0, 0), Pairs(Turned)));
}
