using System;
using System.Threading;
using CrucibleRestoration;
using Xunit;

namespace CrucibleRestorationTests
{
    public class FoodHudScopeTests
    {
        [Theory]
        [InlineData(true, true, true, true)]
        [InlineData(false, true, true, false)]
        [InlineData(true, false, true, false)]
        [InlineData(true, true, false, false)]
        public void WheelChecksBagBeforeCheckingRunAndInventory(bool inRun, bool canMove, bool hasFood, bool allowed)
        {
            bool NativeRunQuery() => !FoodHudScope.HideActiveRun && inRun;
            bool BagOverride()
            {
                using var bag = FoodHudScope.ReadGameplay();
                return NativeRunQuery() && canMove;
            }

            Assert.Equal(inRun && canMove, BagOverride());
            using (FoodHudScope.ShowFood())
            {
                using (FoodHudScope.ShowFood())
                    Assert.Equal(allowed, BagOverride() && !NativeRunQuery() && hasFood);
                Assert.True(FoodHudScope.HideActiveRun);
            }
            Assert.Equal(inRun, NativeRunQuery());
        }

        [Fact]
        public void BagFailureAndSkippedPrefixPreserveOuterHudOnlyOnThisThread()
        {
            using (FoodHudScope.ShowFood())
            {
                default(FoodHudScope).Dispose();
                void FailingBagCheck()
                {
                    using var read = FoodHudScope.ReadGameplay();
                    Assert.False(FoodHudScope.HideActiveRun);
                    throw new InvalidOperationException();
                }
                Assert.Throws<InvalidOperationException>(FailingBagCheck);
                Assert.True(FoodHudScope.HideActiveRun);
                bool otherThread = true;
                var thread = new Thread(() => otherThread = FoodHudScope.HideActiveRun);
                thread.Start();
                thread.Join();
                Assert.False(otherThread);
            }
            Assert.False(FoodHudScope.HideActiveRun);
        }
    }
}
