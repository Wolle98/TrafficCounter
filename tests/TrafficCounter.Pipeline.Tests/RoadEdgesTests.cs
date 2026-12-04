using System.Text.Json;

namespace TrafficCounter.Pipeline.Tests;

/// <summary>Road edges of the camera model for the calibrator's overlay (ADR-0070).</summary>
public class RoadEdgesTests
{
    [Fact]
    public void Edges_AreReadAsPointsAlongAndAcross()
    {
        CameraModelOptions camera = JsonSerializer.Deserialize<CameraModelOptions>(
            """{ "RoadEdges": [[-10, -0.3, 0, 0, 10, -0.4], [-10, 5.2, 10, 5.3], [3, 4]] }""")!;

        IReadOnlyList<IReadOnlyList<(double Along, double Across)>> edges = camera.RoadEdgePoints();

        Assert.Equal(2, edges.Count);
        Assert.Equal([(-10, -0.3), (0, 0), (10, -0.4)], edges[0]);
        Assert.Equal([(-10, 5.2), (10, 5.3)], edges[1]);
    }

    [Fact]
    public void WithoutEdges_NothingIsReturned() => Assert.Empty(new CameraModelOptions().RoadEdgePoints());

    [Fact]
    public void OddNumberOfValues_IsRefused()
    {
        var camera = new CameraModelOptions { RoadEdges = [[0, 0, 5]] };

        Assert.Throws<InvalidOperationException>(() => camera.RoadEdgePoints());
    }

    [Fact]
    public void AcrossAt_InterpolatesBetweenThePointsAndEndsWithTheEdge()
    {
        (double, double)[] edge = [(-10, -0.3), (0, 0), (10, -0.4)];

        Assert.Equal(-0.15, CameraModelOptions.AcrossAt(edge, -5)!.Value, 9);
        Assert.Equal(-0.1, CameraModelOptions.AcrossAt(edge, 2.5)!.Value, 9);
        Assert.Null(CameraModelOptions.AcrossAt(edge, 12));
    }
}
