# Rules and their cases

Written by `OpenRT.Judge cases`; change the cases in `OpenRT.Judge/CaseMaking`, not this file.
The rules are those of [the replay format](../../docs/formats/ortr.md), under its headings.

| Heading | Rule | Cases |
|---|---|---|
| What one hit is worth | Only a hit with no error at all is worth 10000000. | `typing-worth-full`, `mania-worth-full` |
| What one hit is worth | Between two entries of the table the worth is rounded down. | `typing-worth-full`, `mania-worth-full` |
| What one hit is worth | A release is measured on the press curve shrunk by 166 / 273. | `typing-worth-release`, `mania-worth-release` |
| What one hit is worth | The distance on the curve is rounded up to a real tick. | `typing-worth-release`, `mania-worth-release` |
| What one hit is worth | The products of the distance can pass 64 bits. | `typing-worth-release`, `mania-worth-release` |
| What one hit is worth | The windows decide the judgment and the curve the worth, each on its own: a Bad hit can be worth 0. | `typing-worth-bad-zero`, `mania-worth-bad-zero` |
| What one hit is worth | A distance of 1245000 or more on the curve is worth 0. | `typing-worth-bad-zero`, `mania-worth-bad-zero` |
| What one hit is worth | The distance on the curve is in real ticks, so the speed scales it. | `typing-speed`, `mania-speed` |
| Re-judging a Typing replay | The offsets in ticks are the milliseconds times ratePermille times 10. | `typing-speed` |
| Re-judging a Typing replay | A press is ignored when the key is already down. | `typing-press-down` |
| Re-judging a Typing replay | A release is ignored when the key is up, as every key is at the start. | `typing-release-up` |
| Re-judging a Typing replay | A tap is one result and a hold two, its press and its release. | `typing-results` |
| Re-judging a Typing replay | A note not pressed is a miss once note.start + W.Miss has passed; at that tick it can still be hit. | `typing-expiry-press` |
| Re-judging a Typing replay | A held hold misses its release once note.end + R.Miss has passed on the release clock. | `typing-expiry-release` |
| Re-judging a Typing replay | Each window is inclusive. | `typing-expiry-release` |
| Re-judging a Typing replay | A release before note.end - R.Miss lets the hold go early and judges nothing. | `typing-release-early` |
| Re-judging a Typing replay | Only the first time a hold is let go early sets the combo to 0. | `typing-first-break` |
| Re-judging a Typing replay | A missed press is not a time the hold was let go early. | `typing-missed-press` |
| Re-judging a Typing replay | Of several holds that can be taken up, the earliest start is taken. | `typing-takeup-earliest` |
| Re-judging a Typing replay | Of equal starts the hold first in the judging order is taken up. | `typing-takeup-equal-starts` |
| Re-judging a Typing replay | After the last event everything still open is settled by the rules of expiry. | `typing-end` |
| Re-judging a Typing replay | What is overdue is settled earliest deadline first. | `typing-end` |
| Re-judging a Typing replay | Of notes not pressed with one deadline, the earlier start and then the judging order goes first. | `typing-expiry-order` |
| Re-judging a Typing replay | Of held holds with one release deadline, the judging order decides. | `typing-expiry-order` |
| Re-judging a Typing replay | Holds set aside go by the earlier pause, then in the order they were set aside. | `typing-aside-order` |
| Re-judging a Typing replay | A release in a pause sets the hold aside at the pause's judged tick and judges nothing. | `typing-aside-early` |
| Re-judging a Typing replay | A hold set aside before note.end - R.Miss and not pressed again is let go early. | `typing-aside-early` |
| Re-judging a Typing replay | A hold set aside is settled after q + W.Miss as a release at q less the release offset. | `typing-aside-release` |
| Re-judging a Typing replay | A hold set aside is held again by a press judged no later than q + W.Miss. | `typing-aside-resume` |
| Re-judging a Typing replay | A press that holds a hold set aside again does nothing else. | `typing-aside-first` |
| Re-judging a Typing replay | A pause is judged at its tick less the press offset. | `typing-pause-offset` |
| Re-judging a Typing replay | A press is judged less the audio offset, a release less the audio and release offsets. | `typing-offsets` |
| Re-judging a Typing replay | The release window of a held hold passes on the release clock. | `typing-offsets` |
| Re-judging a Typing replay | With no result and no mine hit the accuracy is 10000000. | `typing-empty` |
| Re-judging a Typing replay | Tap, catch and typing notes are judged as taps. | `typing-kinds` |
| Re-judging a Typing replay | Typing inputs and events are merged by raw tick, typing first on a tie. | `typing-tie` |
| Re-judging a Typing replay | A section typed in full is Marvelous at once. | `typing-tie` |
| Re-judging a Typing replay | A typing section is worth 10000000 when Marvelous. | `typing-tie` |
| Re-judging a Typing replay | Before an item is processed, what is overdue at its judged tick is settled. | `typing-overdue-first` |
| Re-judging a Typing replay | A section whose deadline is at or before s is judged at its deadline. | `typing-deadline` |
| Re-judging a Typing replay | An unfinished section is Good from three quarters typed, else Bad from half, else a miss. | `typing-grades` |
| Re-judging a Typing replay | A section is worth 5000000 when Good and 0 when Bad. | `typing-grades` |
| Re-judging a Typing replay | A miss is worth 0. | `typing-grades` |
| Re-judging a Typing replay | Every character outside printable ASCII is taken out of a section's text. | `typing-characters` |
| Re-judging a Typing replay | A typed control character does nothing. | `typing-characters` |
| Re-judging a Typing replay | A section whose prepared text is empty is dropped, and shortens no other. | `typing-empty-section` |
| Re-judging a Typing replay | A section ends at its end or at the next section's start, whichever comes first. | `typing-next-section` |
| Re-judging a Typing replay | A section of no length is dropped but still shortens the one before it. | `typing-empty-time` |
| Re-judging a Typing replay | A section is kept only if its deadline is after its start; equal starts keep chart order. | `typing-same-start` |
| Re-judging a Typing replay | A wrong character with nothing typed is ignored. | `typing-editing` |
| Re-judging a Typing replay | A wrong character after progress blocks the section until it is removed. | `typing-editing` |
| Re-judging a Typing replay | Backspace removes a wrong character first, else the last typed one. | `typing-editing` |
| Re-judging a Typing replay | A character typed outside an active section changes no judgment. | `typing-char-outside` |
| Re-judging a Typing replay | Free typing closes when a kept section has started. | `typing-free-closes` |
| Re-judging a Typing replay | While free typing is open a press judges nothing. | `typing-free-press` |
| Re-judging a Typing replay | A free-typing toggle closes free typing when it is open. | `typing-free-press` |
| Re-judging a Typing replay | Free typing opens only from the quiet window after every started section was judged. | `typing-quiet` |
| Re-judging a Typing replay | The quiet window is 500 x ratePermille x 10 ticks. | `typing-quiet-speed` |
| Re-judging a Typing replay | Free typing does not open while a started section is not yet judged. | `typing-toggle-inside` |
| Re-judging a Typing replay | While a typing section is active a press judges nothing. | `typing-section-press` |
| Re-judging a Typing replay | A hold set aside is held again even while a typing section is active. | `typing-section-resume` |
| Re-judging a Typing replay | While free typing is open no hold set aside is held again. | `typing-free-resume` |
| Re-judging a Typing replay | A press in a pause's slice is a press like any other. | `typing-pause-press` |
| Re-judging a Typing replay | Of equal expiry ticks the order is: typing section, note, hold set aside, release. | `typing-equal-deadline` |
| Re-judging a Typing replay | A release judged beyond R.Miss is a miss. | `typing-aside-late` |
| Re-judging a Typing replay | Combo and score are those of step 6: base + floor(base x (combo - 1) / 20), and a miss ends the combo. | `typing-totals` |
| Re-judging a Typing replay | The accuracy is the sum of what the results are worth divided by their number, rounded down. | `typing-totals` |
| Re-judging a Typing replay | Each window is inclusive, at every level. | `typing-edges-r01` to `typing-edges-r13` |
| The note a press counts for | Between two notes the older one keeps the press while (s - a.start) x 10 < (b.start - a.start) x 7. | `typing-choice-older`, `mania-choice-older` |
| The note a press counts for | At seven tenths of the gap the press counts for the newer note. | `typing-choice-newer`, `mania-choice-newer` |
| The note a press counts for | A note passed over stays open for a later press until its window ends. | `typing-choice-newer`, `mania-choice-newer` |
| The note a press counts for | Of equal starts the first in the judging order is taken. | `typing-choice-equal-starts`, `mania-choice-equal-starts` |
| The note a press counts for | With only one candidate the press takes it. | `typing-choice-equal-starts`, `mania-choice-equal-starts` |
| The note a press counts for | The candidates are the notes of the key not yet judged and within W.Miss of the press. | `typing-choice-window`, `mania-choice-window` |
| The note a press counts for | Mines are not candidates. | `mania-mine-passed` |
| A release after a break | After a break the release is judged Bad at best and worth at most 591958 above level 1. | `typing-first-break`, `mania-first-break` |
| A release after a break | A hold whose press missed has its release judged as after a break. | `typing-missed-press`, `mania-missed-press` |
| A release after a break | At level 1 a release after a break is worth at most 1404900. | `typing-break-level-1`, `mania-break-level-1` |
| Taking up a dropped hold | A press takes a dropped hold up while 3 x s <= 3 x note.end + 2 x Bad of the release windows. | `typing-takeup-end`, `mania-takeup-end` |
| Taking up a dropped hold | A hold waits to be pressed until its release is judged. | `typing-takeup-end`, `mania-takeup-end` |
| Taking up a dropped hold | A hold with no next note on its key has no other limit. | `typing-takeup-end`, `mania-takeup-end` |
| Taking up a dropped hold | A dropped hold can be taken up only while s < next.start. | `typing-takeup-next`, `mania-takeup-next` |
| Taking up a dropped hold | The next note is the one after the hold on its key in order of start; it may start inside the hold. | `typing-takeup-next`, `mania-takeup-next` |
| Taking up a dropped hold | Mines are left out when the next note of a hold is looked for. | `mania-mine-hold` |
| A dropped hold that a later note passes | A waiting hold misses its release at once when a note that starts after its end is pressed. | `typing-passed-press`, `mania-passed-press` |
| A dropped hold that a later note passes | The hit is counted first and the hold's miss right after it, so the miss ends the combo. | `typing-passed-press`, `mania-passed-press` |
| A dropped hold that a later note passes | A hold that was passed cannot be taken up. | `typing-passed-press`, `mania-passed-press` |
| A dropped hold that a later note passes | A waiting hold misses its release at once when a hold that ends after it is released. | `typing-passed-release`, `mania-passed-release` |
| A dropped hold that a later note passes | Only a hit judged other than a miss passes a hold. | `typing-passed-missed`, `mania-passed-missed` |
| A dropped hold that a later note passes | A missed note ends no hold: the hold misses its release when its window ends. | `typing-passed-missed`, `mania-passed-missed` |
| A dropped hold that a later note passes | A hold that comes to wait after such a hit misses its release at that moment. | `typing-passed-later`, `mania-passed-later` |
| A dropped hold that a later note passes | A hold that comes to wait after the hit that passes it misses at the tick it came to wait, even before that hit. | `typing-passed-before`, `mania-passed-before` |
| A dropped hold that a later note passes | Of several passed holds the earlier start misses first, then the judging order. | `typing-passed-order`, `mania-passed-order` |
| Grade | S starts at an accuracy of 9499500. | `typing-grade-border`, `mania-grade-border` |
| Grade | From 95 % the grade is S, and SS only with no Great or worse and no mine hit. | `typing-grade`, `mania-grade` |
| The judging order | The judging order is that of the identity's text, not that of the chart. | `typing-judging-order`, `mania-judging-order` |
| The judging order | A note keeps the place it had before the chart mods. | `mania-judging-order-mirror` |
| Re-judging a VSRG replay | The offsets in ticks are the milliseconds times ratePermille times 10. | `mania-speed` |
| Re-judging a VSRG replay | A press is ignored when the key is already down. | `mania-press-down` |
| Re-judging a VSRG replay | A release is ignored when the key is up, as every key is at the start. | `mania-release-up` |
| Re-judging a VSRG replay | A tap is one result and a hold two, its press and its release. | `mania-results` |
| Re-judging a VSRG replay | A note not pressed is a miss once note.start + W.Miss has passed; at that tick it can still be hit. | `mania-expiry-press` |
| Re-judging a VSRG replay | A held hold misses its release once note.end + R.Miss has passed on the release clock. | `mania-expiry-release` |
| Re-judging a VSRG replay | Each window is inclusive. | `mania-expiry-release` |
| Re-judging a VSRG replay | A release before note.end - R.Miss lets the hold go early and judges nothing. | `mania-release-early` |
| Re-judging a VSRG replay | Only the first time a hold is let go early sets the combo to 0. | `mania-first-break` |
| Re-judging a VSRG replay | A missed press is not a time the hold was let go early. | `mania-missed-press` |
| Re-judging a VSRG replay | Of several holds that can be taken up, the earliest start is taken. | `mania-takeup-earliest` |
| Re-judging a VSRG replay | Of equal starts the hold waiting longest is taken up. | `mania-takeup-equal-starts` |
| Re-judging a VSRG replay | After the last event everything still open is settled by the rules of expiry. | `mania-end` |
| Re-judging a VSRG replay | What is overdue is settled earliest deadline first. | `mania-end` |
| Re-judging a VSRG replay | Of notes not pressed with one deadline, the earlier start and then the judging order goes first. | `mania-expiry-order` |
| Re-judging a VSRG replay | Of held holds with one release deadline, the judging order decides. | `mania-expiry-order` |
| Re-judging a VSRG replay | Holds set aside with one deadline go by the judging order, after the earlier pause. | `mania-aside-order` |
| Re-judging a VSRG replay | A release in a pause sets the hold aside at the pause's judged tick and judges nothing. | `mania-aside-early` |
| Re-judging a VSRG replay | A hold set aside before note.end - R.Miss and not pressed again is let go early. | `mania-aside-early` |
| Re-judging a VSRG replay | A hold set aside is settled after q + W.Miss as a release at q less the release offset. | `mania-aside-release` |
| Re-judging a VSRG replay | A hold set aside is held again by a press judged no later than q + W.Miss. | `mania-aside-resume` |
| Re-judging a VSRG replay | A press that holds a hold set aside again does nothing else. | `mania-aside-first` |
| Re-judging a VSRG replay | A pause is judged at its tick less the press offset. | `mania-pause-offset` |
| Re-judging a VSRG replay | A press is judged less the audio offset, a release less the audio and release offsets. | `mania-offsets` |
| Re-judging a VSRG replay | The release window of a held hold passes on the release clock. | `mania-offsets` |
| Re-judging a VSRG replay | With no result and no mine hit the accuracy is 10000000. | `mania-empty` |
| Re-judging a VSRG replay | no-mines drops every mine. | `mania-no-mines` |
| Re-judging a VSRG replay | no-ln turns every hold into a tap at its start. | `mania-no-ln` |
| Re-judging a VSRG replay | mirror turns the lanes round, and the ids are read ignoring case. | `mania-mirror` |
| Re-judging a VSRG replay | White space around an id is ignored. | `mania-mod-spaces` |
| Re-judging a VSRG replay | An id with anything but a signed 32-bit number in digits after `random=` is no chart mod. | `mania-random-bad` |
| Re-judging a VSRG replay | A sign and white space around the digits of a seed are allowed. | `mania-random-signed` |
| Re-judging a VSRG replay | `random=<seed>` shuffles the lanes with SplitMix64. | `mania-random` |
| Re-judging a VSRG replay | The seed is read as an unsigned 32-bit number. | `mania-random-negative` |
| Re-judging a VSRG replay | random alone, with no `random=<seed>`, is seed 0. | `mania-random-bare` |
| Re-judging a VSRG replay | Of several seeds the last counts. | `mania-random-last` |
| Re-judging a VSRG replay | random alone does not replace a seed. | `mania-random-after` |
| Re-judging a VSRG replay | mirror is applied first and the shuffle after it, in whatever order the ids stand. | `mania-random-mirror` |
| Re-judging a VSRG replay | Scratch lanes never move. | `mania-scratch` |
| Re-judging a VSRG replay | Kinds 0, 2 and 3 are taps. | `mania-kinds` |
| Re-judging a VSRG replay | A note on a column outside keyCount is left out. | `mania-outside-lanes` |
| Re-judging a VSRG replay | A mine is hit by a press within 90 ms. | `mania-mine-window` |
| Re-judging a VSRG replay | With no result and a mine hit the accuracy is 0. | `mania-mine-window` |
| Re-judging a VSRG replay | The score is 0 when the chart holds no result. | `mania-mine-window` |
| Re-judging a VSRG replay | A mine is no result. | `mania-mine-window` |
| Re-judging a VSRG replay | The 90 ms of a mine are scaled by the speed. | `mania-mine-speed` |
| Re-judging a VSRG replay | With no note to take, the earliest mine within reach is hit. | `mania-mine-earliest` |
| Re-judging a VSRG replay | A mine already hit is not hit again. | `mania-mine-earliest` |
| Re-judging a VSRG replay | A mine not before the press and before the note is taken instead of the note. | `mania-mine-before-note` |
| Re-judging a VSRG replay | A mine before the press takes no press from a note. | `mania-mine-passed` |
| Re-judging a VSRG replay | A mine that does not lie before the note takes no press from it. | `mania-mine-behind-note` |
| Re-judging a VSRG replay | A mine hit sets the combo to 0. | `mania-mine-totals` |
| Re-judging a VSRG replay | Each mine hit takes 35000000 from the sum the accuracy comes from. | `mania-mine-totals` |
| Re-judging a VSRG replay | Each mine hit takes 10000000 from the sum the score comes from. | `mania-mine-totals` |
| Re-judging a VSRG replay | A mine not pressed counts for nothing. | `mania-mine-unpressed` |
| Re-judging a VSRG replay | The sums of the accuracy and of the score do not go below 0. | `mania-below-zero` |
| Re-judging a VSRG replay | A miss sets the combo to 0 and any other result adds 1. | `mania-totals` |
| Re-judging a VSRG replay | The accuracy is the sum of what the results are worth divided by their number, rounded down. | `mania-totals` |
| Re-judging a VSRG replay | The score is half the judgments' shares and half their worth, rounded to a millionth of the whole. | `mania-totals` |
| Re-judging a VSRG replay | A press takes a mine before it takes a dropped hold up. | `mania-mine-hold` |
| Re-judging a VSRG replay | A press in a pause's slice only marks the key down. | `mania-pause-press` |
| Re-judging a VSRG replay | What is overdue at a pause's tick is settled before its first event. | `mania-pause-clock` |
| Re-judging a VSRG replay | The events of a pause happen at the pause's tick, whatever their own stored ticks say. | `mania-pause-clock` |
| Re-judging a VSRG replay | Of equal deadlines the order is: the note not yet pressed, the holds, the holds set aside. | `mania-equal-deadline` |
| Re-judging a VSRG replay | Each window is inclusive, at every level. | `mania-edges-r01` to `mania-edges-r13` |
| Re-judging a VSRG replay | no-ln turns every hold and roll into a tap at its start. | `mania-roll-no-ln` |
| Rolls | Every later press of its lane at s makes the deadline max(deadline, s + L). | `mania-roll-kept` |
| Rolls | With deadline >= end the roll is kept, and is settled at the tick end once end < s. | `mania-roll-kept` |
| Rolls | A kept roll's end has the judgment and the worth of its head. | `mania-roll-worth` |
| Rolls | The head is judged by its press as a tap is. | `mania-roll-worth` |
| Rolls | With deadline < end it is dropped, and is settled at the tick deadline once deadline < s. | `mania-roll-dropped` |
| Rolls | A dropped roll cannot be pressed up again. | `mania-roll-dropped` |
| Rolls | The combo ends at the drop, not at the end of the roll. | `mania-roll-dropped` |
| Rolls | A press judged at the deadline itself still counts. | `mania-roll-deadline` |
| Rolls | A head hit at s makes the roll alive, with the deadline max(start, s) + L. | `mania-roll-start` |
| Rolls | A press before the roll's start does not shorten its life. | `mania-roll-start` |
| Rolls | A release does nothing to a roll, and neither does holding the key. | `mania-roll-held` |
| Rolls | A press while the key is down is ignored. | `mania-roll-held` |
| Rolls | A head that is missed ends the roll in a miss at that moment, and the roll is never alive. | `mania-roll-missed-head` |
| Rolls | While a roll of a lane is alive, a note of that lane is a candidate of a press only when s and note.start are at most G apart. | `mania-roll-reach` |
| Rolls | A press with no candidate only keeps the roll alive: it is no result. | `mania-roll-reach` |
| Rolls | A press that takes a note fills the roll up as well. | `mania-roll-reach` |
| Rolls | L = 5000 x ratePermille ticks and G = 1350 x ratePermille ticks: both are real time. | `mania-roll-speed` |
| Rolls | A press fills a roll up whatever else it does, such as hitting a mine. | `mania-roll-mine` |
| Rolls | A press in a pause's slice only marks the key down. | `mania-roll-pause` |
| Rolls | The release offset plays no part, as nothing the player does judges a roll's end. | `mania-roll-offsets` |
| Rolls | Of everything overdue on one raw tick, rolls are settled last, and among themselves in the judging order. | `mania-roll-order` |
| Rolls | A press that only keeps a roll alive takes up no dropped hold. | `mania-roll-dropped-hold` |
| Rolls | A roll's head is a hit like any other for a dropped hold that a later note passes. | `mania-roll-passes` |
| Rolls | A roll's end passes no dropped hold. | `mania-roll-end-passes` |

## Rules no file can reach

| Heading | Rule | Why |
|---|---|---|
| Re-judging a VSRG replay | A hold that ends before it starts ends at its start. | A chart states the length of a hold, which is more than 0. |
| Re-judging a VSRG replay | After note.end + R.Miss the release of a hold set aside by a pause is a miss. | Under rules version 1 a hold that late has missed its release before the pause begins. |
