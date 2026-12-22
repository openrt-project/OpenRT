using OpenRT.Framework.Graphics;
using OpenRT.Skinning;

namespace OpenRT.Tests
{
    /// <summary>
    /// Edit groups of the skin editor's session: a colour picker session or an in-place hex entry is one undo step however
    /// long it takes. The skins are invented and live in memory.
    /// </summary>
    [TestFixture]
    public class SkinEditGroupTests
    {
        /// <summary>A session whose edits never coalesce by time unless a test asks, so only a group can join them.</summary>
        private static SkinEditSession Open()
        {
            var session = new SkinEditSession(new SkinData { Name = "Invented group skin" });
            session.CoalesceWindowMs = 0;
            return session;
        }

        [Test]
        public void ALongGroupWithPausesPastTheCoalesceWindowIsOneStep()
        {
            using var session = Open();
            float start = session.BorderThickness;

            session.BeginGroup();
            for (int value = 4; value <= 9; value++) session.SetBorderThickness(value);
            var token = session.EndGroup();

            Assert.That(token, Is.Not.Null);
            Assert.That(session.BorderThickness, Is.EqualTo(9f));
            Assert.That(session.Undo(), Is.True);
            Assert.That(session.BorderThickness, Is.EqualTo(start));
            Assert.That(session.CanUndo, Is.False);
        }

        [Test]
        public void AGroupMixingTwoFieldsIsOneStep()
        {
            using var session = Open();
            float border = session.BorderThickness;
            float opacity = session.HoldOpacity;
            var snapBefore = session.SnapColours();

            session.BeginGroup();
            session.SetBorderThickness(7);
            session.SetHoldOpacity(0.5f);
            session.SetSnapColour("1", Colour4.FromHex("#123456"));
            session.SetBorderThickness(8);
            Assert.That(session.EndGroup(), Is.Not.Null);

            Assert.That(session.Undo(), Is.True);
            Assert.That(session.BorderThickness, Is.EqualTo(border));
            Assert.That(session.HoldOpacity, Is.EqualTo(opacity));
            Assert.That(session.SnapColours(), Is.EqualTo(snapBefore));
            Assert.That(session.CanUndo, Is.False);
        }

        [Test]
        public void AnEmptyGroupLeavesNoStepAndNoToken()
        {
            using var session = Open();

            session.BeginGroup();

            Assert.That(session.EndGroup(), Is.Null);
            Assert.That(session.CanUndo, Is.False);
        }

        [Test]
        public void AGroupWhoseEditsChangeNothingLeavesNoStepAndNoToken()
        {
            using var session = Open();

            session.BeginGroup();
            session.SetBorderThickness(session.BorderThickness);

            Assert.That(session.EndGroup(), Is.Null);
            Assert.That(session.CanUndo, Is.False);
        }

        [Test]
        public void AGroupBackAtItsStartLeavesNoStepAndKeepsTheEarlierHistory()
        {
            using var session = Open();
            float firstOpacity = session.HoldOpacity;
            session.SetBorderThickness(4);
            session.SetHoldOpacity(0.5f);

            session.BeginGroup();
            session.SetBorderThickness(7);
            session.SetHoldOpacity(0.25f);
            session.SetHoldOpacity(0.5f);
            session.SetBorderThickness(4);
            var token = session.EndGroup();

            Assert.That(token, Is.Null);
            Assert.That(session.BorderThickness, Is.EqualTo(4f));
            Assert.That(session.HoldOpacity, Is.EqualTo(0.5f));
            Assert.That(session.Undo(), Is.True, "the step before the group is the one left");
            Assert.That(session.HoldOpacity, Is.EqualTo(firstOpacity));
            Assert.That(session.BorderThickness, Is.EqualTo(4f));
        }

        [Test]
        public void AValidTokenMeansUndoTakesBackTheWholeGroup()
        {
            using var session = Open();
            float start = session.BorderThickness;

            session.BeginGroup();
            session.SetBorderThickness(6);
            session.SetBorderThickness(9);
            var token = session.EndGroup();

            Assert.That(token, Is.Not.Null);
            Assert.That(session.IsTopUndoStep(token!.Value), Is.True);
            Assert.That(session.Undo(), Is.True);
            Assert.That(session.BorderThickness, Is.EqualTo(start));
        }

        [Test]
        public void ATokenIsInvalidAfterALaterEdit()
        {
            using var session = Open();

            session.BeginGroup();
            session.SetBorderThickness(6);
            var token = session.EndGroup()!.Value;

            session.SetLabelsShown(false);

            Assert.That(session.IsTopUndoStep(token), Is.False);
        }

        [Test]
        public void ATokenIsInvalidAfterItsStepIsUndone()
        {
            using var session = Open();
            session.SetLabelsShown(false);

            session.BeginGroup();
            session.SetBorderThickness(6);
            var token = session.EndGroup()!.Value;
            session.Undo();

            Assert.That(session.CanUndo, Is.True, "an earlier step is on top now");
            Assert.That(session.IsTopUndoStep(token), Is.False);
        }

        [Test]
        public void ATokenIsInvalidAfterItsStepFellOffTheStepCap()
        {
            using var session = Open();

            session.BeginGroup();
            session.SetBorderThickness(6);
            var token = session.EndGroup()!.Value;
            for (int i = 0; i < SkinEditSession.MaxUndoSteps; i++) session.SetBorderThickness(i % 2 == 0 ? 2 : 3);

            Assert.That(session.IsTopUndoStep(token), Is.False);
            int undone = 0;
            while (session.Undo()) undone++;
            Assert.That(undone, Is.EqualTo(SkinEditSession.MaxUndoSteps));
            Assert.That(session.BorderThickness, Is.EqualTo(6f), "the oldest step left starts from the state the group made");
        }

        [Test]
        public void AnEditAfterAGroupDoesNotMergeIntoTheGroupsStep()
        {
            using var session = Open();
            session.CoalesceWindowMs = 60_000;

            session.BeginGroup();
            session.SetBorderThickness(4);
            session.EndGroup();
            session.SetBorderThickness(5);

            Assert.That(session.Undo(), Is.True);
            Assert.That(session.BorderThickness, Is.EqualTo(4f));
            Assert.That(session.Undo(), Is.True);
            Assert.That(session.CanUndo, Is.False);
        }

        [Test]
        public void RedoPutsBackAnUndoneGroupInOneStepAndItsTokenIsValidAgain()
        {
            using var session = Open();

            session.BeginGroup();
            session.SetBorderThickness(6);
            session.SetHoldOpacity(0.5f);
            session.SetBorderThickness(8);
            var token = session.EndGroup()!.Value;
            session.Undo();
            Assert.That(session.CanRedo, Is.True);

            Assert.That(session.Redo(), Is.True);

            Assert.That(session.BorderThickness, Is.EqualTo(8f));
            Assert.That(session.HoldOpacity, Is.EqualTo(0.5f));
            Assert.That(session.CanRedo, Is.False);
            Assert.That(session.IsTopUndoStep(token), Is.True);
        }

        [Test]
        public void UndoWhileAGroupIsOpenEndsTheGroupFirst()
        {
            using var session = Open();
            session.SetLabelsShown(false);
            float start = session.BorderThickness;

            session.BeginGroup();
            session.SetBorderThickness(7);
            session.SetHoldOpacity(0.5f);
            Assert.That(session.Undo(), Is.True);

            Assert.That(session.BorderThickness, Is.EqualTo(start));
            Assert.That(session.LabelsShown, Is.False, "only the group was undone");
            Assert.That(session.EndGroup(), Is.Null, "the group already ended");

            session.SetBorderThickness(5);
            session.SetBorderThickness(6);
            Assert.That(session.Undo(), Is.True);
            Assert.That(session.BorderThickness, Is.EqualTo(5f), "edits after the forced end are outside any group");
        }

        [Test]
        public void RedoAndFlushWhileAGroupIsOpenEndTheGroupToo()
        {
            using var session = Open();

            session.BeginGroup();
            session.SetBorderThickness(7);
            Assert.That(session.Redo(), Is.False);
            session.SetBorderThickness(8);
            session.SetBorderThickness(9);
            Assert.That(session.Undo(), Is.True);
            Assert.That(session.BorderThickness, Is.EqualTo(8f));

            session.BeginGroup();
            session.SetBorderThickness(3);
            session.Flush();
            session.SetBorderThickness(4);
            Assert.That(session.Undo(), Is.True);
            Assert.That(session.BorderThickness, Is.EqualTo(3f));
        }

        [Test]
        public void NestedGroupsAreOneStepEndedByTheOutermostEnd()
        {
            using var session = Open();
            float start = session.BorderThickness;

            session.BeginGroup();
            session.SetBorderThickness(6);
            session.BeginGroup();
            session.SetHoldOpacity(0.5f);
            Assert.That(session.EndGroup(), Is.Null, "the inner end leaves the group open");
            session.SetBorderThickness(8);
            var token = session.EndGroup();

            Assert.That(token, Is.Not.Null);
            Assert.That(session.IsTopUndoStep(token!.Value), Is.True);
            Assert.That(session.Undo(), Is.True);
            Assert.That(session.BorderThickness, Is.EqualTo(start));
            Assert.That(session.CanUndo, Is.False);
        }

        [Test]
        public void AGroupBackAtItsStartAfterAnUndoKeepsTheRedoSteps()
        {
            using var session = Open();
            session.SetBorderThickness(4);
            session.SetBorderThickness(6);
            session.Undo();
            Assert.That(session.CanRedo, Is.True);

            session.BeginGroup();
            session.SetBorderThickness(8);
            session.SetBorderThickness(4);
            Assert.That(session.EndGroup(), Is.Null);

            Assert.That(session.CanRedo, Is.True);
            Assert.That(session.Redo(), Is.True);
            Assert.That(session.BorderThickness, Is.EqualTo(6f));
            Assert.That(session.CanRedo, Is.False);
        }

        [Test]
        public void AGroupBackAtItsStartOnAFullHistoryKeepsTheOldestStep()
        {
            using var session = Open();
            float original = session.BorderThickness;
            for (int i = 0; i < SkinEditSession.MaxUndoSteps; i++) session.SetBorderThickness(i % 2 == 0 ? 3 : 4);
            float current = session.BorderThickness;

            session.BeginGroup();
            session.SetBorderThickness(current + 3);
            session.SetBorderThickness(current);
            Assert.That(session.EndGroup(), Is.Null);

            int undone = 0;
            while (session.Undo()) undone++;
            Assert.That(undone, Is.EqualTo(SkinEditSession.MaxUndoSteps));
            Assert.That(session.BorderThickness, Is.EqualTo(original), "the oldest step is still there");
        }

        [Test]
        public void AnEmptyGroupDoesNotSplitACoalescingRun()
        {
            using var session = Open();
            session.CoalesceWindowMs = 60_000;
            float start = session.BorderThickness;

            session.SetBorderThickness(4);
            session.BeginGroup();
            session.EndGroup();
            session.SetBorderThickness(5);

            Assert.That(session.Undo(), Is.True);
            Assert.That(session.BorderThickness, Is.EqualTo(start));
            Assert.That(session.CanUndo, Is.False);
        }

        [Test]
        public void EndingAGroupThatWasNeverBegunDoesNothing()
        {
            using var session = Open();

            Assert.That(session.EndGroup(), Is.Null);

            session.SetBorderThickness(6);
            session.SetBorderThickness(7);
            Assert.That(session.Undo(), Is.True);
            Assert.That(session.BorderThickness, Is.EqualTo(6f), "edits stay separate steps");
        }
    }
}
