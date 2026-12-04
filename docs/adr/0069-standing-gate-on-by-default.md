# ADR-0069: The standing gate is on by default

- **Status:** accepted
- **Date:** 2026-11-13
- **Stage:** 1
- **Extends:** [ADR-0065](0065-turned-late-and-standing-tracks.md) (standing gate built as a switch)

## Context

ADR-0065 built the standing gate: a track that has stood on one point for 2 s only takes detections lying on its last box, so a vehicle driving past cannot take the track of a parked or waiting vehicle along. It stayed off, because in the hour it was built for it changed nothing, and because it has a risk: a vehicle that waited and moves off while hidden by oncoming traffic is no longer found again by stitching. ADR-0065 asked for a run over all reference videos and a decision of its own.

That run is done, with the own model, 15 frames per second, the motion gate and all rules of ADR-0065 to ADR-0068.

## Options considered

1. **Switch it on** (`Tracker:StandingGateAfter` 2 s).
2. **Leave it off.** The other rules already recover most of what a track taken along costs.
3. **A longer time** (parked vehicles stand for a quarter of an hour, waiting ones for two minutes at most). ADR-0065 measured that the track of a standing vehicle rarely lives long, because it ends with every pause of the motion gate; a longer time would switch the rule off in practice.

## Decision

Option 1. `TrackerSettings.StandingGateAfter` is 2 s by default; zero switches the rule off.

Over the 49 reference videos (3,734 vehicles):

| | right | missed | extra | accuracy |
|---|---|---|---|---|
| with ADR-0065 to ADR-0067 | 3,685 | 45 | 25 | 98.03 % |
| with ADR-0068 as well | 3,685 | 45 | 22 | 98.11 % |
| with the standing gate as well | 3,686 | 44 | 21 | 98.16 % |

The gate recovers a car in a rainy night and removes a second passage of a truck by day; no vehicle is lost and no extra is added. It keeps about 16,000 detections off standing tracks in 44 of the 49 videos, so the case it guards against is frequent; in all but two of them the other rules had already put the count right. The feared loss (a waiting vehicle that moves off while hidden) did not occur.

The gate works in the tracker only and does not change how often the detector runs.

## Consequences

- Positive: a passing vehicle keeps its own track with its own class votes and speed samples, instead of inheriting those of the vehicle it passed; two more passages are right.
- Negative / risks: the gain in counts is small (2 of 3,734). A vehicle that stood for more than 2 s and moves off while fully hidden starts a new track; if that happens beyond the line it is not counted. This did not occur in the reference videos.
- Follow-up work: none. The hand counts were checked against image sequences after this run: nine passages were missing, three entries were more than 1.5 s off the crossing and one entry was a duplicate with the wrong direction. With the corrected hand counts (3,742 vehicles) the same run is at 3,698 right, 40 missed and 9 extra (98.59 %); the run before ADR-0065 is at 3,666, 72 and 20 (97.45 %). Later runs compare against the corrected files.
