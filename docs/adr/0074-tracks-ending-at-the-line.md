# ADR-0074: A track that ends at the line in full drive is counted

- **Status:** accepted
- **Date:** 2026-11-15
- **Stage:** 1
- **Extends:** [ADR-0065](0065-turned-late-and-standing-tracks.md) (late starts)

## Context

A tractor was detected well (confidence 0.6–0.9) for 1.1 s as it approached the line, then entered a patch of glare and was not detected again until it had left the image. Its track ended with the box reaching from 11 px before the line to 530 px before it; the point that counts, the middle of the lower edge, was still 270 px short. The vehicle was not counted. Keeping the track longer (ADR-0073) does not help when the vehicle is never seen again.

ADR-0065 counts the mirror image: a track first seen just beyond the line that drives away from it.

## Options considered

1. **Count by the front edge instead of the middle of the box.** Changes the crossing time and position of every passage, and with them the speed zone and the matching against hand counts.
2. **Count a track that ends with its front at the line while driving towards it at speed.** A vehicle cannot stop or turn off within half its own length.
3. **Leave it:** one vehicle in an hour.

## Decision

Option 2, switched by `Site:EarlyEndFraction` (0.04 of the image width; 0: off). When a track is removed without its point having crossed, it is counted if

- the front edge of its last box was at most that far before the line,
- it drove towards the line over its whole life and in its last frames at no less than `EarlyEndMinSpeedRatio` (1) box heights per second, and covered at least half a box width,
- it did not stand before (ADR-0075), and it has the minimum number of frames and age of a late start.

The crossing time is extrapolated from the last position and the speed. Like a late start the passage gives way to any other passage in the same direction within `LateStartDuplicateSeconds`, so a vehicle whose track is picked up again just beyond the line is counted once.

## Consequences

- Positive: the tractor is counted, with the class and the speed measured before the line (23.8 km/h; the second camera measured 23.6 km/h).
- Negative / risks: a vehicle that brakes hard right at the line and turns off or parks with its front on the line would be counted. No extra passage came from this rule in the reference videos (figures in ADR-0075).
- Follow-up work: none.
