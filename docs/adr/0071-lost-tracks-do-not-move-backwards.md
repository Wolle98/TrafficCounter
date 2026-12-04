# ADR-0071: A lost track is not continued behind where it was last seen

- **Status:** accepted
- **Date:** 2026-11-15
- **Stage:** 1
- **Extends:** [ADR-0020](0020-local-traffic-situation.md) (stitching of lost tracks)

## Context

Stitching (ADR-0020) re-attaches a lost track to a detection near its path. The distance is measured in box sizes and in every direction, and only the box height is compared. In an hour with a low sun two kinds of wrong stitches showed:

- A weak false detection (confidence 0.1–0.3) as high as a car and as wide as three quarters of the image lay around the far lane. A car lost in glare was stitched to it; the track then stood there for 28 s, the car was counted only when the false detection ended, and without a speed. Six more tracks in the first minutes ended early the same way.
- A tractor was lost in glare just before the line. The car following it appeared 1.8 s later, 340 px behind where the tractor was last seen, and continued the tractor's track: one passage instead of two, without a speed.

In both cases the detection reaches or lies behind the track, seen in its direction of travel.

## Options considered

1. **Compare the box width as well as the height.** The false box was twice as wide as the car; a vehicle entering the image is legitimately found again more than twice as wide, and the following car is no wider than the tractor.
2. **Reject detections of another class or of low confidence.** The first re-detection of a real vehicle in glare is often weak and of another class.
3. **Reject what lies behind the track.** Occlusion and glare only hide parts of a vehicle; they never extend it backwards, and a vehicle that drives does not come back.

## Decision

Option 3. A lost track that drives (average speed over its last two seconds at least `SlowSpeed` box heights per second) is not stitched to a detection whose rear edge, or whose centre, lies more than `TrackerSettings.StitchMaxBackward` typical box widths (0.25) behind the rear edge or the centre of its last box. Zero switches the rule off.

A standing track is exempt: its direction is noise, and it is found again where it stood. Without this exemption the rule produced an extra passage in one reference video, where the track of a parked trailer was refused its own place and stitched to another standing object beyond the line.

The figures for this and the four decisions made with it (ADR-0072 to ADR-0075) are in ADR-0075.

## Consequences

- Positive: a vehicle lost in glare keeps its own passage, time and speed; the vehicle following it gets its own track.
- Negative / risks: a vehicle of which only the front was seen before an occlusion and which reappears in full has its rear edge behind the last box; if that is more than a quarter of its usual width, it starts a new track. This did not cost a vehicle in the reference videos.
- Follow-up work: none.
