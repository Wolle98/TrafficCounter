using TrafficCounter.Core;
using TrafficCounter.Core.Geometry;

namespace TrafficCounter.Counting.Tests;

/// <summary>
/// A vehicle whose track ends with its front at the line while driving at speed is counted (ADR-0074); a few frames
/// of a piece of a vehicle are not counted beside it (ADR-0072).
/// </summary>
public class EarlyEndTests
{
    // Vertical counting line at x = 500; a vehicle driving right-to-left crosses onto the positive side: direction A.
    private static readonly LineSegment Line = new(new Point2(500, 100), new Point2(500, 400));
    private static readonly DateTimeOffset T0 = new(2026, 11, 14, 16, 16, 0, TimeSpan.FromHours(1));
    private static readonly TimeSpan FrameInterval = TimeSpan.FromMilliseconds(40);

    private static CountingEngine Engine(float earlyEnd = 40, float partShare = 0) =>
        new(new CountingSettings(Line, HysteresisPixels: 8, EmitDistancePixels: 10_000, EmitDelaySeconds: 0,
            EarlyEndPixels: earlyEnd, PartOfVehicleShare: partShare));

    /// <summary>Box 200 px wide and 100 px high whose bottom-center lies at (x, 300).</summary>
    private static TrackedObject Obj(int id, float x, VehicleClass cls = VehicleClass.Car, float width = 200) =>
        new(id, new BoundingBox(x - (width / 2), 200, width, 100), cls, 0.9f);

    private static List<VehiclePassageEvent> Run(CountingEngine engine, params (int Id, int FirstFrame, float[] Xs, VehicleClass Class)[] tracks)
    {
        List<VehiclePassageEvent> events = [];
        int frames = tracks.Max(t => t.FirstFrame + t.Xs.Length) + 1;
        for (int frame = 0; frame < frames; frame++)
        {
            List<TrackedObject> active = [];
            List<int> removed = [];
            foreach ((int id, int first, float[] xs, VehicleClass cls) in tracks)
            {
                if (frame >= first && frame < first + xs.Length)
                {
                    active.Add(Obj(id, xs[frame - first], cls, cls == VehicleClass.Bicycle ? 60 : 200));
                }
                else if (frame == first + xs.Length)
                {
                    removed.Add(id);
                }
            }

            events.AddRange(engine.Process(new TrackingResult(T0 + (FrameInterval * frame), active, removed)));
        }

        return events;
    }

    private static float[] Xs(float from, float step, int count) => [.. Enumerable.Range(0, count).Select(i => from + (step * i))];

    [Fact]
    public void A_track_ending_with_its_front_at_the_line_in_full_drive_is_counted()
    {
        // 20 px per frame (500 px/s, five box heights per second); the last box reaches from 510 to 710.
        List<VehiclePassageEvent> events = Run(Engine(), (1, 0, Xs(1000, -20, 20), VehicleClass.Car));

        VehiclePassageEvent passage = Assert.Single(events);
        Assert.Equal(TravelDirection.A, passage.Direction);
        Assert.True(passage.Track!.LateStart); // the crossing was not seen
        // 110 px to go at 500 px/s after the last frame (frame 19).
        Assert.Equal(T0 + (FrameInterval * 19) + TimeSpan.FromSeconds(0.22), passage.PassedAt, TimeSpan.FromMilliseconds(30));
    }

    [Fact]
    public void A_track_ending_further_before_the_line_or_slowly_is_not_counted()
    {
        Assert.Empty(Run(Engine(), (1, 0, Xs(1000, -20, 15), VehicleClass.Car))); // front still 100 px before the line
        Assert.Empty(Run(Engine(), (1, 0, Xs(660, -2, 26), VehicleClass.Car))); // 50 px/s: it may stop or turn off
        Assert.Empty(Run(Engine(earlyEnd: 0), (1, 0, Xs(1000, -20, 20), VehicleClass.Car))); // switched off
    }

    [Fact]
    public void A_track_that_stood_before_is_not_counted_from_an_early_end()
    {
        // A fixed false detection stands for 4 s, then its box is pushed towards the line by a vehicle driving past.
        float[] xs = [.. Enumerable.Repeat(900f, 100), .. Xs(880, -20, 14)];

        Assert.Empty(Run(Engine(), (1, 0, xs, VehicleClass.Bus)));
    }

    [Fact]
    public void A_track_that_ends_standing_where_it_stood_before_has_not_driven_through()
    {
        // A fixed false detection stands 20 px before the line; a vehicle driving past pushes its box 40 px across,
        // where it stays until the track ends (ADR-0075). A vehicle that waited there and then drives on is counted.
        float[] wandering = [.. Enumerable.Repeat(520f, 100), .. Enumerable.Repeat(480f, 100)];
        float[] waiting = [.. Enumerable.Repeat(520f, 100), .. Xs(500, -20, 20)];

        Assert.Empty(Run(Engine(earlyEnd: 0), (1, 0, wandering, VehicleClass.Bus)));
        Assert.Single(Run(Engine(earlyEnd: 0), (1, 0, waiting, VehicleClass.Car)));
    }

    [Fact]
    public void The_vehicle_itself_is_not_counted_twice_when_its_track_continues_beyond_the_line()
    {
        // Track 1 ends at the line; track 2 picks the vehicle up 0.3 s later just beyond the line and drives on.
        List<VehiclePassageEvent> events = Run(
            new CountingEngine(new CountingSettings(Line, HysteresisPixels: 8, EmitDistancePixels: 10_000, EmitDelaySeconds: 0,
                EarlyEndPixels: 40, LateStartPixels: 150)),
            (1, 0, Xs(1000, -20, 20), VehicleClass.Car), (2, 27, Xs(460, -20, 20), VehicleClass.Car));

        Assert.Single(events);
    }

    [Fact]
    public void A_few_frames_of_a_two_wheeler_at_the_crossing_of_a_motor_vehicle_are_a_part_of_it()
    {
        // The car is not detected for 0.4 s around the line; meanwhile a piece of it is taken for a bicycle for four
        // frames. A cyclist tracked for a second beside a car stays (ADR-0072).
        float[] car = [.. Xs(1000, -20, 20), .. Enumerable.Repeat(float.NaN, 10), .. Xs(400, -20, 15)];
        List<VehiclePassageEvent> piece = RunWithGaps(Engine(earlyEnd: 0, partShare: 0.5f), (1, car, VehicleClass.Car), (2, Gap(22, Xs(540, -20, 4)), VehicleClass.Bicycle));
        List<VehiclePassageEvent> cyclist = RunWithGaps(Engine(earlyEnd: 0, partShare: 0.5f), (1, car, VehicleClass.Car), (2, Gap(10, Xs(600, -20, 30)), VehicleClass.Bicycle));
        List<VehiclePassageEvent> alone = RunWithGaps(Engine(earlyEnd: 0, partShare: 0.5f), (2, Gap(22, Xs(540, -20, 4)), VehicleClass.Bicycle));

        Assert.Equal(VehicleClass.Car, Assert.Single(piece).Class);
        Assert.Equal(2, cyclist.Count);
        Assert.Single(alone);
    }

    private static float[] Gap(int frames, float[] xs) => [.. Enumerable.Repeat(float.NaN, frames), .. xs];

    /// <summary>Like <see cref="Run"/>, with NaN for frames in which a track is not reported; tracks end after their last position.</summary>
    private static List<VehiclePassageEvent> RunWithGaps(CountingEngine engine, params (int Id, float[] Xs, VehicleClass Class)[] tracks)
    {
        List<VehiclePassageEvent> events = [];
        int frames = tracks.Max(t => t.Xs.Length) + 30;
        for (int frame = 0; frame < frames; frame++)
        {
            List<TrackedObject> active = [];
            List<int> removed = [];
            foreach ((int id, float[] xs, VehicleClass cls) in tracks)
            {
                if (frame < xs.Length && !float.IsNaN(xs[frame]))
                {
                    active.Add(Obj(id, xs[frame], cls, cls == VehicleClass.Bicycle ? 60 : 200));
                }
                else if (frame == xs.Length + 25)
                {
                    removed.Add(id); // the tracker drops a track a second after its last detection
                }
            }

            events.AddRange(engine.Process(new TrackingResult(T0 + (FrameInterval * frame), active, removed)));
        }

        return events;
    }
}
