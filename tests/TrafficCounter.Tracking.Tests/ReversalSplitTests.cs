using TrafficCounter.Core;
using TrafficCounter.Core.Geometry;

namespace TrafficCounter.Tracking.Tests;

/// <summary>A track that turns around was taken over by an oncoming vehicle and continues under a new id (ADR-0065).</summary>
public class ReversalSplitTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 11, 17, 30, 0, TimeSpan.FromHours(1));
    private const double Fps = 15;

    private static Detection Car(float centerX, float bottom = 400, float width = 300, float height = 160) =>
        new(new BoundingBox(centerX - (width / 2), bottom - height, width, height), VehicleClass.Car, 0.9f);

    private static DateTimeOffset Frame(int index) => T0 + TimeSpan.FromSeconds(index / Fps);

    /// <summary>One car drives to the left, an oncoming one takes its place and drives back to the right.</summary>
    private static (List<TrackedObject> Seen, List<int> Removed) LeftThenBack(TrackerSettings settings)
    {
        var tracker = new ByteTracker(settings);
        tracker.SetHorizontalExtent(0, 1920);
        List<TrackedObject> seen = [];
        List<int> removed = [];
        for (int i = 0; i < 70; i++)
        {
            float x = i < 30 ? 1300 - (30 * i) : 430 + (30 * (i - 30));
            TrackingResult result = tracker.Update([Car(x, bottom: i < 30 ? 400 : 430)], Frame(i));
            seen.AddRange(result.Active);
            removed.AddRange(result.RemovedTrackIds);
        }

        return (seen, removed);
    }

    [Fact]
    public void Track_that_turns_around_continues_under_a_new_id()
    {
        (List<TrackedObject> seen, List<int> removed) = LeftThenBack(new TrackerSettings { ReversalSplitRatio = 0.75 });

        int[] ids = [.. seen.Select(t => t.TrackId).Distinct()];
        Assert.Equal(2, ids.Length);
        Assert.Contains(ids[0], removed);

        // The new id starts soon after the turn, long before the vehicle is back where the first one started.
        float firstOfSecond = seen.First(t => t.TrackId == ids[1]).Box.Center.X;
        Assert.InRange(firstOfSecond, 430 + 200, 430 + 400);
        Assert.All(seen.Where(t => t.TrackId == ids[1]).Zip(seen.Where(t => t.TrackId == ids[1]).Skip(1)),
            pair => Assert.True(pair.Second.Box.Center.X > pair.First.Box.Center.X));
    }

    [Fact]
    public void Track_that_turns_around_keeps_its_id_without_the_split()
    {
        (List<TrackedObject> seen, _) = LeftThenBack(new TrackerSettings { ReversalSplitRatio = 0 });
        Assert.Single(seen.Select(t => t.TrackId).Distinct());
    }

    [Fact]
    public void Vehicle_driving_on_after_a_stop_is_not_split()
    {
        var tracker = new ByteTracker(new TrackerSettings { ReversalSplitRatio = 0.75 });
        tracker.SetHorizontalExtent(0, 1920);
        List<TrackedObject> seen = [];
        for (int i = 0; i < 90; i++)
        {
            // Drives, waits two seconds with a jittering box, drives on.
            float x = i < 30 ? 300 + (25 * i) : i < 60 ? 1050 + (i % 3 * 8) : 1050 + (25 * (i - 60));
            seen.AddRange(tracker.Update([Car(x)], Frame(i)).Active);
        }

        Assert.Single(seen.Select(t => t.TrackId).Distinct());
    }
}
