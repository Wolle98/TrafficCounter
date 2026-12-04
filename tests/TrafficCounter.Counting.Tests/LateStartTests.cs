using TrafficCounter.Core;
using TrafficCounter.Core.Geometry;

namespace TrafficCounter.Counting.Tests;

/// <summary>A vehicle detected only beyond the line and driving away from it is counted (ADR-0065).</summary>
public class LateStartTests
{
    // Vertical counting line at x = 500; a vehicle driving right-to-left crosses onto the positive side: direction A.
    private static readonly LineSegment Line = new(new Point2(500, 100), new Point2(500, 400));
    private static readonly DateTimeOffset T0 = new(2026, 11, 11, 17, 30, 0, TimeSpan.FromHours(1));
    private static readonly TimeSpan FrameInterval = TimeSpan.FromMilliseconds(40);
    private readonly List<UncountedTrack> _uncounted = [];

    private static CountingEngine Engine(float lateStart = 150) =>
        new(new CountingSettings(Line, HysteresisPixels: 8, EmitDistancePixels: 10_000, EmitDelaySeconds: 0, LateStartPixels: lateStart));

    /// <summary>Box 80 px wide and 50 px high whose bottom-center lies at (x, 300).</summary>
    private static TrackedObject Obj(int id, float x) => new(id, new BoundingBox(x - 40, 250, 80, 50), VehicleClass.Car, 0.9f);

    /// <summary>
    /// Runs the tracks frame by frame: each gives the x position per frame from its first frame on; a track is
    /// removed in the frame after its last position.
    /// </summary>
    private List<VehiclePassageEvent> Run(CountingEngine engine, params (int Id, int FirstFrame, float[] Xs)[] tracks)
    {
        List<VehiclePassageEvent> events = [];
        _uncounted.Clear();
        int frames = tracks.Max(t => t.FirstFrame + t.Xs.Length) + 1;
        for (int frame = 0; frame < frames; frame++)
        {
            List<TrackedObject> active = [];
            List<int> removed = [];
            foreach ((int id, int first, float[] xs) in tracks)
            {
                if (frame >= first && frame < first + xs.Length)
                {
                    active.Add(Obj(id, xs[frame - first]));
                }
                else if (frame == first + xs.Length)
                {
                    removed.Add(id);
                }
            }

            events.AddRange(engine.Process(new TrackingResult(T0 + (FrameInterval * frame), active, removed)));
            _uncounted.AddRange(engine.Uncounted);
        }

        return events;
    }

    private static float[] Drive(float from, float step, int frames) => [.. Enumerable.Range(0, frames).Select(i => from + (step * i))];

    [Fact]
    public void Track_starting_beyond_the_line_and_driving_away_is_counted()
    {
        // First seen 40 px beyond the line at 500 px/s: it crossed 0.08 s before its first frame.
        List<VehiclePassageEvent> events = Run(Engine(), (1, 5, Drive(460, -20, 20)));

        VehiclePassageEvent passage = Assert.Single(events);
        Assert.Equal(TravelDirection.A, passage.Direction);
        Assert.True(passage.Track!.LateStart);
        Assert.Equal(T0 + (FrameInterval * 5) - TimeSpan.FromSeconds(0.08), passage.PassedAt, TimeSpan.FromMilliseconds(5));
    }

    [Fact]
    public void Works_in_the_other_direction()
    {
        VehiclePassageEvent passage = Assert.Single(Run(Engine(), (1, 0, Drive(530, 20, 20))));
        Assert.Equal(TravelDirection.B, passage.Direction);
    }

    [Fact]
    public void Off_by_default()
    {
        Assert.Empty(Run(Engine(lateStart: 0), (1, 0, Drive(460, -20, 20))));
    }

    [Fact]
    public void Track_starting_far_beyond_the_line_is_not_counted()
    {
        Assert.Empty(Run(Engine(), (1, 0, Drive(300, -20, 14))));
    }

    [Fact]
    public void Track_starting_slowly_is_not_counted()
    {
        // 50 px/s, one box height per second: pulling out of a parking place, not driving through.
        Assert.Empty(Run(Engine(), (1, 0, Drive(460, -2, 60))));
    }

    [Fact]
    public void Track_that_stood_beyond_the_line_and_moves_off_is_not_counted()
    {
        float[] xs = [.. Enumerable.Repeat(460f, 75), .. Drive(460, -20, 20)]; // 3 s standing, then driving away
        Assert.Empty(Run(Engine(), (1, 0, xs)));
    }

    [Fact]
    public void Track_driving_towards_the_line_is_not_counted_early()
    {
        // Starts 40 px before the line: counted by the crossing itself, once.
        VehiclePassageEvent passage = Assert.Single(Run(Engine(), (1, 0, Drive(540, -20, 20))));
        Assert.False(passage.Track!.LateStart);
    }

    [Fact]
    public void Second_track_of_a_vehicle_that_already_crossed_is_not_counted_again()
    {
        // The first track crosses the line and breaks off; the vehicle gets a new track 100 px beyond the line.
        List<VehiclePassageEvent> events = Run(Engine(), (1, 0, Drive(600, -20, 8)), (2, 10, Drive(400, -20, 15)));
        Assert.Equal(1, Assert.Single(events).TrackId);
        Assert.Equal(UncountedReason.Duplicate, Assert.Single(_uncounted).Reason);
    }

    [Fact]
    public void Track_on_a_part_of_a_vehicle_that_is_still_tracked_is_not_counted()
    {
        // A long vehicle crosses with track 1; its front gets a track of its own beyond the line, overlapping it.
        Assert.Single(Run(Engine(), (1, 0, Drive(600, -20, 30)), (2, 6, Drive(440, -20, 20))));
    }

    [Fact]
    public void Track_right_ahead_of_one_approaching_the_line_is_not_counted()
    {
        // A headlight cone 80 px ahead of the vehicle gets a track beyond the line before the vehicle crosses. Its
        // gap to the vehicle changes, so it is not taken for a towing vehicle with the real one as its trailer.
        Assert.Single(Run(Engine(), (1, 0, Drive(660, -20, 30)), (2, 4, Drive(480, -22, 20))));
    }

    [Fact]
    public void Vehicle_following_a_counted_one_at_a_distance_is_counted()
    {
        // Track 1 crosses normally; one second later another vehicle is first seen beyond the line.
        List<VehiclePassageEvent> events = Run(Engine(), (1, 0, Drive(600, -20, 45)), (2, 30, Drive(460, -20, 20)));
        Assert.Equal([1, 2], events.Select(e => e.TrackId).Order());
    }
}
