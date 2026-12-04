# ADR-0064: Trailers in the hand count

- **Status:** accepted
- **Date:** 2026-11-10
- **Stage:** 1

## Context

The counter counts a trailer with the towing vehicle and stores the number in `TrailerCount` (ADR-0013, ADR-0047). Whether that is right on real combinations is still open (roadmap 1.16). The hand count cannot answer it: the annotator has no trailer mark, and a combination is one key press when the towing vehicle crosses. A trailer counted as a vehicle of its own shows up in the regression as an extra passage, but nothing tells whether a trailer was seen, missed or invented. The reference videos contain enough combinations to measure this.

## Options considered

1. **A trailer mark on the hand count entry:** a key adds a trailer to the selected entry; the regression compares the number with `TrailerCount` of the matched passage.
2. **A trailer class in the annotator,** marked as an entry of its own when the trailer crosses. This contradicts the rule of one entry per combination and would need its own matching.
3. **Checking trailers only by eye** in collected training samples. This covers only the vehicles the collection picked and gives no figure per video.

## Decision

We choose option 1, because it keeps one entry per combination and needs no new matching.

- The ground truth file gets a sixth column `trailers` (empty for none). Older files without the column read as without trailers.
- In the annotator, `a` adds a trailer to the selected entry and `A` removes one (0 to 3). The entry and the counts of the video show the trailers.
- A video counts as annotated for trailers once it has at least one trailer mark. Only such videos enter the trailer check, so the older hand counts without marks do not produce false errors. Whoever starts marking trailers in a video therefore marks all of them.
- On the matched passages of these videos the regression reports: combinations counted, of these with the right number of trailers and without their trailer, and vehicles without a trailer counted with one. A trailer counted as a vehicle of its own stays an extra passage of the counting accuracy.

## Consequences

- Positive: item 1.16 can be measured on the reference videos, and new hand counts carry the trailers with little effort.
- Negative / risks: a video with only some of its trailers marked distorts the figure; that is a matter of care when annotating. Combinations the counter missed as a whole are counted as missed vehicles and get no trailer verdict.
- Follow-up work: mark the trailers in the existing reference videos and in the next hand counts, then evaluate 1.16 with the regression.
