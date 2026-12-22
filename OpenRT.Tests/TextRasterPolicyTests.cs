using NUnit.Framework;
using OpenRT.Graphics.Fonts;

namespace OpenRT.Tests
{
    [TestFixture]
    public class TextRasterPolicyTests
    {
        private static TextRasterPolicy Policy(bool deferral, double budgetMs = 2.0) => new(budgetMs) { Deferral = deferral };

        [TestCase(TextPriority.Immediate)]
        [TestCase(TextPriority.Budgeted)]
        [TestCase(TextPriority.Deferred)]
        public void WithoutDeferralEveryLineIsRasterisedInItsCall(TextPriority priority)
        {
            var policy = Policy(deferral: false);
            policy.BeginFrame();
            policy.Charge(1000.0);

            Assert.That(policy.RasteriseNow(priority), Is.True, "a visual snapshot shows every line");
        }

        [Test]
        public void AnImmediateLineIsRasterisedInItsCallEvenWhenTheBudgetIsSpent()
        {
            var policy = Policy(deferral: true, budgetMs: 1.0);
            policy.BeginFrame();
            policy.Charge(5.0);

            Assert.That(policy.RasteriseNow(TextPriority.Immediate), Is.True);
        }

        [Test]
        public void ADeferredLineIsNeverRasterisedInItsCall()
        {
            var policy = Policy(deferral: true);
            policy.BeginFrame();

            Assert.That(policy.RasteriseNow(TextPriority.Deferred), Is.False);
        }

        [Test]
        public void ABudgetedLineIsRasterisedInItsCallWhileTheBudgetLasts()
        {
            var policy = Policy(deferral: true, budgetMs: 2.0);
            policy.BeginFrame();

            Assert.That(policy.RasteriseNow(TextPriority.Budgeted), Is.True);
            policy.Charge(1.9);
            Assert.That(policy.RasteriseNow(TextPriority.Budgeted), Is.True, "the budget is not spent yet");
            policy.Charge(0.2);
            Assert.That(policy.RasteriseNow(TextPriority.Budgeted), Is.False, "what exceeds it is left to the workers");
        }

        [Test]
        public void TimeChargedPastTheBudgetLeavesBudgetedLinesToTheWorkers()
        {
            var policy = Policy(deferral: true, budgetMs: 2.0);
            policy.BeginFrame();

            policy.Charge(2.5);

            Assert.That(policy.RasteriseNow(TextPriority.Budgeted), Is.False);
        }

        [Test]
        public void ANewFrameStartsWithAFreshBudget()
        {
            var policy = Policy(deferral: true, budgetMs: 2.0);
            policy.BeginFrame();
            policy.Charge(10.0);

            policy.BeginFrame();

            Assert.That(policy.RasteriseNow(TextPriority.Budgeted), Is.True);
        }

        [Test]
        public void ABudgetOfZeroLeavesEveryBudgetedLineToTheWorkers()
        {
            var policy = Policy(deferral: true, budgetMs: 1.5);
            policy.BeginFrame();
            Assert.That(policy.RasteriseNow(TextPriority.Budgeted), Is.True);

            policy.SyncBudgetMs = 0.0;
            policy.BeginFrame();

            Assert.That(policy.RasteriseNow(TextPriority.Budgeted), Is.False);
            Assert.That(policy.RasteriseNow(TextPriority.Immediate), Is.True, "lines that must be drawn in their frame still are");
        }

        [Test]
        public void TurningDeferralOffAgainRasterisesEverythingInItsCall()
        {
            var policy = Policy(deferral: true);
            policy.BeginFrame();
            Assert.That(policy.RasteriseNow(TextPriority.Deferred), Is.False);

            policy.Deferral = false;

            Assert.That(policy.RasteriseNow(TextPriority.Deferred), Is.True);
        }
    }
}
