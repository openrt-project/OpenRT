# Lane randomization

How the Mania Random mod (`random=<seed>`) permutes non-scratch lanes from a signed 32-bit seed using SplitMix64 and Fisher-Yates shuffle, applied after Mirror. [Replay format](../formats/ortr.md#re-judging-a-vsrg-replay) gives the exact formula.

In code: `OpenRT/Gameplay/Mods/VsrgChartTransforms.cs`, `RandomVersion`

## 2026-12-31

- Changed: the first version with a date. Locks the seeded SplitMix64 Fisher-Yates lane permutation, Mirror-before-Random ordering, and scratch-lane isolation as a versioned part of Mania judging rules.
- Why: replays store only the starting Random seed, so any change to lane ordering would re-judge saved Mania plays against the wrong columns.
- Features: none
- Old data: any change to lane randomization must also give every Mania judging rule and R7 evaluation a new dated version.
- Examples: OpenRT.Tests/Fixtures/Versions/lane-randomization/2026-12-31/
- Change: #271
