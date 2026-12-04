# ADR-0073: A fast lost track is kept while the vehicle must still be in view

- **Status:** accepted
- **Date:** 2026-11-15
- **Stage:** 1
- **Extends:** [ADR-0020](0020-local-traffic-situation.md) (lost-track timeout that depends on speed)

## Context

ADR-0020 removes a fast track that was not detected for 1 s. With a low sun the detector does not see vehicles of the far lane in a patch of glare in the middle of the image, which lies on the counting line. In one hour five vehicles were lost there for 1.1–1.4 s and found again beyond the line as new tracks, too far beyond it to count as late starts (ADR-0065). None of the five was counted.

The timeout is short because a fast vehicle leaves the image within a second or two, and a track kept longer could be stitched to another vehicle entering at the edge.

## Options considered

1. **A longer timeout for all fast tracks.**
2. **A longer timeout only while the vehicle cannot have left.** Carried on at its average velocity from where it was last seen, the track is still between the left and right edge of the analysed area.
3. **A wider late-start distance.** Counts the vehicle, but as a new track without the class votes and the speed samples from before the line, and a late start gives way to any other passage of that moment.

## Decision

Option 2. `TrackerSettings.LostTimeoutInView` (2 s) applies to a fast lost track for as long as its position, extrapolated with the average velocity of its last two seconds, lies inside the horizontal extent; after that `LostTimeoutMoving` (1 s) applies as before. A value not above `LostTimeoutMoving` switches the rule off.

A speed is not stored for a passage whose positions in the measuring zone have a gap of more than 0.5 s: the positions before and after the gap come from different parts of the box, and two runs over the same passage gave 22.7 and 31.5 km/h where the second camera measured 24.8 km/h.

## Consequences

- Positive: four of the five vehicles are counted by their own track, with their class votes from before the gap (the fifth by ADR-0074). Two more vehicles are counted in two rainy night recordings.
- Negative / risks: a track kept for up to 2 s can be stitched to another vehicle on its path; ADR-0071 excludes what lies behind it, and the reversal split (ADR-0065) what comes towards it. Passages across a detection gap have no speed.
- Follow-up work: the cause is the image, not the tracker: training samples from such hours for the model.
