using TrafficCounter.Core;
using TrafficCounter.Core.Geometry;

namespace TrafficCounter.Tracking.Tests;

/// <summary>A vehicle driving past cannot take the track of a standing vehicle along (ADR-0065, ADR-0069).</summary>
public class StandingGateTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 11, 17, 30, 0, TimeSpan.FromHours(1));
    private const double Fps = 15;
    private const int StandingFrames = 60; // 4 s, longer than StandingGateAfter

    private static readonly TrackerSettings Gate = new();

    private static Detection Car(float centerX, float bottom = 300, float confidence = 0.9f, float width = 300, float height = 160) =>
        new(new BoundingBox(centerX - (width / 2), bottom - height, width, height), VehicleClass.Car, confidence);

    private static DateTimeOffset Frame(int index) => T0 + TimeSpan.FromSeconds(index / Fps);

    private static ByteTracker Tracker(TrackerSettings settings)
    {
        var tracker = new ByteTracker(settings);
        tracker.SetHorizontalExtent(0, 1920);
        return tracker;
    }

    /// <summary>Lets a car stand at <paramref name="centerX"/> and returns the id of its track.</summary>
    private static int Stand(ByteTracker tracker, float centerX)
    {
        TrackingResult result = null!;
        for (int i = 0; i < StandingFrames; i++)
        {
            result = tracker.Update([Car(centerX + (i % 2))], Frame(i)); // one pixel of jitter
        }

        return Assert.Single(result.Active).TrackId;
    }

    /// <summary>
    /// A car enters at the left edge and drives past the standing one, 30 px per frame. While it covers the standing
    /// car, only the moving car is detected.
    /// </summary>
    private static List<TrackedObject> DrivePast(ByteTracker tracker)
    {
        List<TrackedObject> seen = [];
        for (int i = 0; i < 50; i++)
        {
            float x = 60 + (30 * i);
            bool hidden = x is > 80 and < 420;
            Detection[] detections = hidden ? [Car(x, bottom: 330)] : [Car(200), Car(x, bottom: 330)];
            seen.AddRange(tracker.Update(detections, Frame(StandingFrames + i)).Active);
        }

        return seen;
    }

    [Fact]
    public void Passing_vehicle_does_not_take_the_standing_track_along()
    {
        ByteTracker tracker = Tracker(Gate);
        int standingId = Stand(tracker, 200);

        List<TrackedObject> seen = DrivePast(tracker);

        Assert.All(seen.Where(t => t.TrackId == standingId), t => Assert.InRange(t.Box.Center.X, 150, 250));
        int movingId = Assert.Single(seen.Select(t => t.TrackId).Distinct(), id => id != standingId);
        Assert.True(seen.Last(t => t.TrackId == movingId).Box.Center.X > 1400);
        Assert.Equal(standingId, seen.Last(t => t.Box.Center.X < 300).TrackId); // the standing car kept its track
        Assert.True(tracker.StandingGateCount > 0);
    }

    [Fact]
    public void Without_the_gate_the_passing_vehicle_takes_the_track_along()
    {
        ByteTracker tracker = Tracker(Gate with { StandingGateAfter = TimeSpan.Zero });
        int standingId = Stand(tracker, 200);

        List<TrackedObject> seen = DrivePast(tracker);

        Assert.Contains(seen, t => t.TrackId == standingId && t.Box.Center.X > 600);
    }

    [Fact]
    public void Standing_vehicle_moving_off_keeps_its_track()
    {
        ByteTracker tracker = Tracker(Gate);
        int standingId = Stand(tracker, 200);

        // Accelerates from standstill by 2 px per frame each frame, up to 30 px per frame.
        List<TrackedObject> seen = [];
        float x = 200;
        float speed = 0;
        for (int i = 0; i < 60; i++)
        {
            speed = Math.Min(30, speed + 2);
            x += speed;
            seen.AddRange(tracker.Update([Car(x)], Frame(StandingFrames + i)).Active);
        }

        Assert.All(seen, t => Assert.Equal(standingId, t.TrackId));
        Assert.True(seen[^1].Box.Center.X > 1400);
    }

    [Fact]
    public void Standing_vehicle_hidden_for_a_moment_keeps_its_track()
    {
        ByteTracker tracker = Tracker(Gate);
        int standingId = Stand(tracker, 200);

        // A vehicle passes in front: for a second only half of the standing car is detected, then all of it again.
        for (int i = 0; i < 15; i++)
        {
            tracker.Update([Car(275, width: 150)], Frame(StandingFrames + i));
        }

        TrackingResult back = tracker.Update([Car(200)], Frame(StandingFrames + 15));
        Assert.Equal(standingId, Assert.Single(back.Active).TrackId);
    }
}
