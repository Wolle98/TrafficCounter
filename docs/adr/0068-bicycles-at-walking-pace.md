# ADR-0068: Bicycles at walking pace are not counted

- **Status:** accepted
- **Date:** 2026-11-13
- **Stage:** 3
- **Extends:** [ADR-0050](0050-slow-e-scooters-everywhere.md) (slow e-scooters); replaces the consequence of [ADR-0020](0020-local-traffic-situation.md) that a pushed bicycle is counted as a bicycle

## Context

The own model now and then takes a pedestrian for a bicycle: a pram, a walker, a man carrying a parcel. In the 49 reference videos (3,734 vehicles) four such "bicycles" are counted, at 3.1, 3.5, 5.0 and 5.7 km/h. Since the motion gate sees slow movement (ADR-0067), slow pedestrians reach the detector more often, and one of the four is new because of that.

ADR-0048 and ADR-0050 drop e-scooters slower than 8 km/h for the same reason. Bicycles were left alone: ADR-0020 accepted that a pedestrian pushing a bicycle on the footpath is counted as a bicycle, and cyclists ride more slowly than e-scooters.

How slowly real cyclists ride shows in the matched passages of the reference videos: the slowest bicycle is measured at 6.0 km/h, the next at 7.8 km/h, 14 of about 190 below 12 km/h. In the live count since the camera has a speed scale, 16 of 1,986 bicycles (0.8 %) are slower than 5.5 km/h.

## Options considered

1. **Drop bicycles slower than 5.5 km/h**, on the footpath and on the road.
2. **The limit of the e-scooters (8 km/h).** Would drop real cyclists: children, cyclists setting off or turning in.
3. **Wait for a model that knows pedestrians** (training images of pedestrians without boxes). It takes time and rarely removes all mistakes, as ADR-0048 noted for the e-scooters.

## Decision

Option 1: `Site:SlowBicycleMaxKmh` (5.5; null switches it off). A passage of class bicycle with a speed below that is not counted. As for e-scooters the speed of the passage decides, or the mean speed over the zone if it stopped there; a passage without any speed is counted. The rule needs the speed scale, not the kerbs.

Measured with the own model, 15 frames per second and the motion gate over the 49 reference videos: 3,685 right, 45 missed and 22 extra (98.11 %) instead of 25 extra (98.03 %). The three pedestrians at 3.1, 3.5 and 5.0 km/h are gone, no bicycle is lost.

A bicycle pushed at walking pace is thereby no longer counted. That is what the count is for: a pushed bicycle is a pedestrian.

## Consequences

- Positive: three of the four pedestrians taken for bicycles are gone; no cyclist of the reference videos is lost.
- Negative / risks: the margin is small (5.7 km/h for a pram, 6.0 km/h for a cyclist), and the speed of a two-wheeler from few positions is rough. A cyclist creeping along at walking pace is not counted. About 0.8 % of the bicycles counted so far fall below the limit; daily bicycle counts drop by that much, and counts from before the change are not corrected.
- Follow-up work: pedestrians taken for an e-scooter at jogging pace (one case, 10 km/h) or for a car (one case, a man with dogs, 4 km/h) remain.
