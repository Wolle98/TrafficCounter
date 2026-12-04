using OpenCvSharp;
using TrafficCounter.Counting;
using TrafficCounter.Vision;

namespace TrafficCounter.Pipeline.Tests;

/// <summary>The camera model follows a turned camera from the features of the drift reference (ADR-0070).</summary>
public class CameraFollowerTests
{
    private const int Width = 1280;
    private const int Height = 720;

    private static readonly Rect[] Zones = [new Rect(60, 30, 480, 240), new Rect(720, 40, 480, 260)];

    private static SiteOptions Site() => new()
    {
        Camera = new CameraModelOptions
        {
            ReferenceWidth = Width,
            ReferenceHeight = Height,
            Focal = 900,
            PrincipalX = 640,
            PrincipalY = 360,
            K1 = -0.15,
            DistortionScale = 640,
            Rotation = [(Math.PI / 2) + 0.4, 0, 0],
            Center = [0, 0, 5],
            Ground = [0, 0, 0],
            RoadOrigin = [0, 16],
            RoadAxis = [1, 0],
            AcrossAxis = [0, -1],
        },
    };

    /// <summary>Synthetic scene with plenty of corners above a featureless road.</summary>
    private static Mat Scene()
    {
        var image = new Mat(Height, Width, MatType.CV_8UC3, new Scalar(90, 110, 120));
        var random = new Random(7);
        for (int i = 0; i < 500; i++)
        {
            var box = new Rect(random.Next(0, Width - 40), random.Next(0, 330), random.Next(8, 40), random.Next(8, 40));
            Cv2.Rectangle(image, box, Scalar.All(random.Next(0, 255)), -1);
        }

        Cv2.Rectangle(image, new Rect(0, 420, Width, 250), new Scalar(60, 60, 60), -1);
        return image;
    }

    /// <summary>The scene as the turned camera sees it: every pixel looks up where its direction was in the old image.</summary>
    private static Mat SeenBy(Mat scene, CameraModel old, CameraModel turned)
    {
        using var mapX = new Mat(Height, Width, MatType.CV_32FC1);
        using var mapY = new Mat(Height, Width, MatType.CV_32FC1);
        for (int y = 0; y < Height; y++)
        {
            for (int x = 0; x < Width; x++)
            {
                (double dx, double dy, double dz) = turned.Direction(x, y);
                (double X, double Y) from = old.Project(old.Center[0] + (dx * 500), old.Center[1] + (dy * 500), old.Center[2] + (dz * 500)) ?? (-1, -1);
                mapX.Set(y, x, (float)from.X);
                mapY.Set(y, x, (float)from.Y);
            }
        }

        var moved = new Mat();
        Cv2.Remap(scene, moved, mapX, mapY, InterpolationFlags.Linear, BorderTypes.Replicate);
        return moved;
    }

    private static CameraModel Turned(CameraModel model) =>
        model.WithRotation([model.Rotation[0] + 0.007, model.Rotation[1] - 0.009, model.Rotation[2] + 0.005]);

    [Fact]
    public void Turned_camera_is_followed_from_the_drift_reference()
    {
        SiteOptions site = Site();
        CameraModel old = site.Camera!.Model.ForFrame(Width, Height);
        CameraModel turned = Turned(old);
        using Mat scene = Scene();
        DriftReference reference = DriftMonitor.CreateReference(scene, Zones);
        using Mat moved = SeenBy(scene, old, turned);

        CameraRefit? refit = CameraFollower.Follow(site, moved, reference);

        Assert.NotNull(refit);
        Assert.True(refit.Succeeded, refit.Failure);
        Assert.True(refit.RmsBefore > 3, $"before {refit.RmsBefore}");
        Assert.True(refit.RmsAfter < 1.5, $"after {refit.RmsAfter}");
        foreach ((double along, double across) in new[] { (0.0, 0.0), (8, 3), (-9, 5) })
        {
            (double wx, double wy, double wz) = old.OnRoad(along, across);
            (double X, double Y) expected = turned.Project(wx, wy, wz)!.Value;
            (double X, double Y) fitted = refit.Model!.Project(wx, wy, wz)!.Value;
            Assert.True(Math.Abs(expected.X - fitted.X) < 0.7 && Math.Abs(expected.Y - fitted.Y) < 0.7, $"{along}/{across}: {expected} against {fitted}");
        }

        CameraFollower.Apply(site, refit);
        Assert.Equal(refit.Model!.Rotation, site.Camera.Rotation);
        Assert.Contains("camera turned by", CameraFollower.Describe(refit));
    }

    [Fact]
    public void Unmoved_camera_shows_no_movement()
    {
        SiteOptions site = Site();
        using Mat scene = Scene();
        DriftReference reference = DriftMonitor.CreateReference(scene, Zones);

        CameraRefit? refit = CameraFollower.Follow(site, scene, reference);

        Assert.NotNull(refit);
        Assert.True(refit.Succeeded, refit.Failure);
        Assert.True(refit.RmsBefore < 0.5, $"before {refit.RmsBefore}");
        Assert.True(refit.AngleDegrees < 0.02);
    }

    [Fact]
    public void Nothing_to_follow_without_camera_model_or_reference()
    {
        using Mat scene = Scene();
        DriftReference reference = DriftMonitor.CreateReference(scene, Zones);

        Assert.Null(CameraFollower.Follow(new SiteOptions(), scene, reference));
        Assert.Null(CameraFollower.Follow(Site(), scene, null));
    }

    [Fact]
    public void Image_of_another_size_is_not_followed()
    {
        using Mat scene = Scene();
        DriftReference reference = DriftMonitor.CreateReference(scene, Zones);
        using var band = new Mat(scene, new Rect(0, 100, Width, 400));

        CameraRefit? refit = CameraFollower.Follow(Site(), band, reference);

        Assert.NotNull(refit);
        Assert.False(refit.Succeeded);
        Assert.StartsWith("not followed", CameraFollower.Describe(refit));
    }

    [Fact]
    public void Scene_without_features_is_not_followed()
    {
        using Mat scene = Scene();
        DriftReference reference = DriftMonitor.CreateReference(scene, Zones);
        using var blank = new Mat(Height, Width, MatType.CV_8UC3, new Scalar(80, 80, 80));

        CameraRefit? refit = CameraFollower.Follow(Site(), blank, reference);

        Assert.NotNull(refit);
        Assert.False(refit.Succeeded);
    }

    [Fact]
    public void New_orientation_is_written_and_the_rest_of_the_file_kept()
    {
        string path = Path.Combine(Path.GetTempPath(), $"tc-camera-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(path, """
                {
                  "TrafficCounter": {
                    "Site": { "CameraName": "street", "Camera": { "Focal": 900, "Rotation": [1.9, 0, 0], "Center": [0, 0, 5] } },
                    "Detector": { "ModelPath": "model.onnx" }
                  }
                }
                """);

            SiteConfigurationFile.WriteCameraRotation(path, [1.90123456789, -0.004, 0.002]);

            SiteOptions site = SiteConfigurationFile.Read(path);
            Assert.Equal([1.90123457, -0.004, 0.002], site.Camera!.Rotation);
            Assert.Equal([0, 0, 5], site.Camera.Center);
            Assert.Equal(900, site.Camera.Focal);
            Assert.Equal("street", site.CameraName);
            Assert.Contains("model.onnx", File.ReadAllText(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Orientation_is_not_written_into_a_file_without_camera_model()
    {
        string path = Path.Combine(Path.GetTempPath(), $"tc-camera-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(path, """{ "TrafficCounter": { "Site": { "CameraName": "street" } } }""");

            Assert.Throws<InvalidOperationException>(() => SiteConfigurationFile.WriteCameraRotation(path, [1, 0, 0]));
        }
        finally
        {
            File.Delete(path);
        }
    }
}
