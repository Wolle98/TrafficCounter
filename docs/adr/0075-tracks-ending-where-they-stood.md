# ADR-0075: A track that ends standing where it stood has not driven through

- **Status:** accepted
- **Date:** 2026-11-15
- **Stage:** 1
- **Extends:** [ADR-0065](0065-turned-late-and-standing-tracks.md) (standing tracks)

## Context

A fixed false detection (glare on a barrier, taken for a bus with a confidence of up to 0.9) stood beside the counting line for 21 minutes as one track. Each vehicle driving past changed its box; the middle of its lower edge jumped by 50–130 px and changed sides of the line 25 times. When the track ended it stood on the other side, 150 px from where it had started, and was counted as a passage.

Two attempts did not hold: ignoring changes of sides while the track rests fails because each jump ends the rest, and ignoring changes of sides at low speed fails because the jumps are fast.

## Options considered

1. **Require a minimum travel in box widths.** A long truck that fills the image moves its box centre by less than a quarter of its width while it passes.
2. **Do not count tracks of a low mean speed.** Vehicles that wait at the line and then drive on are slow on average as well.
3. **Compare where the track ends with where it stood before.** A vehicle that waited and drives through ends far away or in motion; a fixed object ends standing where it stood.

## Decision

Option 3. A track that stood (`StandingSeconds` within the standing radius) before its point changed sides, and that stands in its last frame less than `StandingRadiusRatio` (0.25) widths of its widest box from where it stood then, is not counted. A vehicle that stops only beyond the line, or that waited and then drives on, is counted as before. The rule follows the standing rules and is off with `StandingSeconds` 0.

## Figures for ADR-0071 to ADR-0075

Own model, 15 frames per second, motion gate.

One hour with a low sun, recorded by both cameras at once (no hand count; the two cameras now agree on every passage, 103 in one direction and 118 in the other):

| | before | with the five rules |
|---|---|---|
| camera behind the pane | 98 / 118 (five missed in glare, one car counted as a bicycle) | 103 / 118 |
| second camera | 104 / 118 (the boom counted as a bicycle; one car 28 s late and without speed) | 103 / 118 |

The 49 reference videos (3,742 hand-counted vehicles):

| | right | missed | extra |
|---|---|---|---|
| before | 3,698 | 40 | 9 |
| with the five rules | 3,700 | 38 | 9 |

Two videos change, both rainy nights with one more vehicle each; no video is worse. Recall of bicycles, e-scooters and motorcycles is unchanged.

## Consequences

- Positive: a fixed false detection at the line is not counted, however long it lives and however its box moves.
- Negative / risks: a vehicle that waited before the line, crossed it by less than a quarter of its width and stands there until its track ends is not counted. It has not passed the site.
- Follow-up work: the false detection itself is a matter for the model (training samples of the barrier in low sun).
