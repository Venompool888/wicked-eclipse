using CrucibleRestoration;
using Xunit;

namespace CrucibleRestorationTests
{
    public sealed class BossRushHudTests
    {
        private const int Zone = 1129824205;
        private const int DonorAZone = -1626030785;
        private const int DonorBZone = -874381071;
        private const int WarrickZone = 414716789;

        [Theory]
        [InlineData(1, WarrickZone, 0, false, WarrickZone, 0)]
        [InlineData(2, DonorAZone, 0, false, DonorAZone, 0)]
        [InlineData(4, DonorAZone, 0, false, DonorAZone, 0)]
        [InlineData(5, DonorBZone, 0, false, DonorBZone, 0)]
        [InlineData(2, Zone, 0, false, Zone, 0)]
        [InlineData(7, Zone, 0, false, null, 7)]
        [InlineData(7, Zone, 0, false, Zone, 7)]
        [InlineData(7, Zone, 1, false, Zone, 0)]
        [InlineData(7, Zone, 0, true, Zone, 0)]
        public void ReusedArenaOnlyClaimsBrokenVowRoomSevenAndLeavesDonorZonesNative(int room, int zone, long bounty,
            bool duel, int? view, int expected)
        {
            Assert.Equal(expected, BossRushHudPolicy.ViewedRoom(room, zone, bounty, duel, view));
            Assert.Equal("失落女猎手", BossRushHudPolicy.ResolveName(DonorAZone, "失落女猎手"));
            Assert.Equal("变异者沃里克", BossRushHudPolicy.ResolveName(DonorAZone, "变异者沃里克"));
            Assert.Equal("看守人", BossRushHudPolicy.ResolveName(DonorBZone, "看守人"));
        }

        [Theory]
        [InlineData(Zone, 0, false, null, true)]
        [InlineData(Zone, 0, false, Zone, true)]
        [InlineData(0, 0, false, null, false)]
        [InlineData(Zone, 1, false, Zone, false)]
        [InlineData(Zone, 0, true, Zone, false)]
        [InlineData(Zone, 0, false, 12, false)]
        [InlineData(12, 0, false, Zone, false)]
        public void OnlyTheLocalFinalBattleQualifies(int zone, long bounty, bool duel, int? view, bool expected)
        {
            Assert.Equal(expected, BossRushHudPolicy.Matches(zone, bounty, duel, view));
            Assert.Equal(7, BossRushHudPolicy.Room);
            Assert.Equal(-1736484318, BossRushPolicy.BossInstance(BossRushHudPolicy.Room));
        }

        [Theory]
        [InlineData(-1, false)] // Wipe or inactive run.
        [InlineData(6, false)]
        [InlineData(7, true)]
        [InlineData(8, false)] // Reward room, even if battle metadata has not cleared.
        public void OnlyRoomSevenKeepsTheEncounterHud(int room, bool expected) =>
            Assert.Equal(expected, BossRushHudPolicy.IsInEncounterRoom(room));

        [Theory]
        [InlineData("颠覆者达拉克", "背誓人")]
        [InlineData("福斯泰德達拉克", "破誓人")]
        [InlineData("Falstead Darak", "Broken Vow")]
        [InlineData("变异者沃里克", "变异者沃里克")]
        [InlineData("Darak", "Darak")]
        [InlineData("custom label", "custom label")]
        [InlineData(null, null)]
        public void AReusedLabelIsCorrectedOnlyHereAndOnlyOnce(string original, string expected)
        {
            Assert.Equal(original, BossRushHudPolicy.ResolveName(0, original));
            var actual = BossRushHudPolicy.ResolveName(Zone, original);
            Assert.Equal(expected, actual);
            Assert.Equal(actual, BossRushHudPolicy.ResolveName(Zone, actual));
        }

        [Theory]
        [InlineData(6, "native body", "native shield", "破誓人", "堡壘")]
        [InlineData(7, "native body", "native shield", "背誓人", "壁垒")]
        [InlineData(0, "Falstead Darak", "native shield", "Broken Vow", "Bulwark")]
        [InlineData(1, "Général Darak", "Rempart", "Serment brisé", "Rempart")]
        [InlineData(8, "native body", "native shield", "native body", "native shield")]
        [InlineData(99, null, " ", "Broken Vow", "Bulwark")]
        public void EachBarUsesTheSelectedLanguageOrPreservesANativeTranslation(int language,
            string body, string shield, string expectedBody, string expectedShield)
        {
            Assert.Equal(expectedBody, BossRushHudPolicy.ExecutionerName(language, body));
            Assert.Equal(expectedShield, BossRushHudPolicy.BulwarkName(language, shield));
        }

        [Fact]
        public void SurvivingBodyInSlotZeroKeepsItsNonEnglishTranslation()
        {
            Assert.Equal("Serment brisé", BossRushHudPolicy.ResolveBarName(1, true, null,
                (true, "Serment brisé"), (false, "Rempart")));
            Assert.Equal("Serment brisé", BossRushHudPolicy.ResolveBarName(1, true, " ",
                (true, "Serment brisé"), (false, "Rempart")));
        }

        [Fact]
        public void HudNameCachePreservesTranslationsByLanguageRoleAndEntity()
        {
            var cache = new BossRushHudPolicy.HudNameCache();
            cache.Sync(1, 100UL, 200UL);
            cache.Store(1, true, 100UL, "Serment brisé");
            cache.Store(1, false, 200UL, "Rempart");
            Assert.Equal("Serment brisé", cache.Get(1, true, 100UL));
            Assert.Equal("Rempart", cache.Get(1, false, 200UL));
            Assert.True(cache.MatchesOtherRole(1, false, "Serment brisé"));
            Assert.False(cache.MatchesOtherRole(1, false, "Rempart"));

            // Shield dies: body keeps cached French label.
            cache.Sync(1, 100UL, 0UL);
            Assert.Equal("Serment brisé", cache.Get(1, true, 100UL));
            Assert.Null(cache.Get(1, false, 200UL));

            // Language change clears cached entries.
            cache.Sync(2, 100UL, 0UL);
            Assert.Null(cache.Get(1, true, 100UL));
            Assert.Null(cache.Get(2, true, 100UL));
        }

        [Theory]
        [InlineData("Serment brisé", "Rempart")]
        [InlineData(null, "Rempart")]
        [InlineData("Custom shield", "Custom shield")]
        public void ShieldMovingToSlotZeroUsesItsOwnTranslation(string native, string expected)
        {
            Assert.Equal(expected, BossRushHudPolicy.ResolveBarName(1, false, native,
                (true, "Serment brisé"), (false, "Rempart")));
        }

        [Fact]
        public void WaitingForBindingsDoesNotBlockDamageUpdatesOrShieldHandoffs()
        {
            var reader = new FrameReader();
            BossRushHudPolicy.Bars Tick(long body, long shield)
            {
                reader.Body = body;
                reader.Shield = shield;
                return BossRushHudPolicy.ReadBars(ref reader, (_, error) => throw error);
            }

            Assert.Equal(0, Tick(0, 0).Count);
            Assert.Equal(0, Tick(0, 0).Count);
            Assert.Equal((0, -1), Tick(100, 0).Slots);
            var both = Tick(75, 40);
            Assert.Equal((0, 1), both.Slots);
            Assert.Equal(0.75f, both.Body.Health);
            Assert.Equal(1f, both.Shield.Health);
            Assert.Equal(0.5f, Tick(75, 20).Shield.Health);
            Assert.Equal((0, -1), Tick(50, 0).Slots);
            Assert.Equal(1f, Tick(25, 40).Shield.Health);
            var survivor = Tick(0, 10);
            Assert.Equal((-1, 0), survivor.Slots);
            Assert.Equal(0.25f, survivor.Shield.Health);
            Assert.Equal(0, Tick(0, 0).Count);
        }

        private struct FrameReader : BossRushHudPolicy.IBarReader
        {
            public long Body, Shield;

            public BossRushHudPolicy.Bar Read(bool body)
            {
                var amount = body ? Body : Shield;
                return amount == 0 ? default : new(BossRushHudPolicy.HealthRatio(amount, body ? 100 : 40), 0f);
            }
        }

        [Fact]
        public void ThreeShieldReadErrorsDoNotDiscardBodyOrDisableTheFourthFrame()
        {
            int faults = 0;
            var reader = new FailingShieldReader();
            for (int i = 0; i < 4; ++i)
            {
                var bars = BossRushHudPolicy.ReadBars(ref reader, (body, _) => { Assert.False(body); ++faults; });
                Assert.Equal(0.75f, bars.Body.Health);
                Assert.Equal(i == 3 ? 2 : 1, bars.Count);
                Assert.Equal(i == 3 ? 0.5f : 0f, bars.Shield.Health);
            }
            Assert.Equal(3, faults);
        }

        private struct FailingShieldReader : BossRushHudPolicy.IBarReader
        {
            public int Calls;
            public BossRushHudPolicy.Bar Read(bool body)
            {
                if (body) return new(0.75f, 0f);
                if (++Calls <= 3) throw new System.InvalidOperationException();
                return new(0.5f, 0.2f);
            }
        }

        [Fact]
        public void MissingBodyDoesNotDiscardTheSurvivingShield()
        {
            var reader = new MissingBodyReader();
            var bars = BossRushHudPolicy.ReadBars(ref reader, (body, _) => Assert.True(body));
            Assert.Equal((-1, 0), bars.Slots);
            Assert.Equal(1, bars.Count);
            Assert.Equal(0.25f, bars.Shield.Health);
        }

        private struct MissingBodyReader : BossRushHudPolicy.IBarReader
        {
            public BossRushHudPolicy.Bar Read(bool body) => body
                ? throw new System.InvalidOperationException()
                : new(0.25f, 0.1f);
        }

        [Theory]
        [InlineData(0, 0f, 1, true)]
        [InlineData(1, 0f, 1, true)]
        [InlineData(1, 1f, 1, false)]
        [InlineData(1, 1f, 2, true)]
        [InlineData(2, 1f, 1, true)]
        [InlineData(1, 1f, 0, true)]
        [InlineData(0, 0f, 0, false)]
        public void EmptyOrInvisibleNativePublicationCanBeRebuilt(int count, float alpha, int desired, bool rebuild) =>
            Assert.Equal(rebuild, BossRushHudPolicy.RebuildPublication(count, alpha, desired));

        [Theory]
        [InlineData(0, 0, 0)]
        [InlineData(-10, 80, 0)]
        [InlineData(20, 80, 0.25f)]
        [InlineData(120, 80, 1)]
        [InlineData(15, 0, 0)]
        public void HealthUsesTheCurrentEntityMaximum(long hp, long max, float ratio) =>
            Assert.Equal(ratio, BossRushHudPolicy.HealthRatio(hp, max));

        [Fact]
        public void ConfirmedDamageReportsOnceAndResetsForANewEntity()
        {
            var trace = new BossRushHudPolicy.HealthTrace();
            Assert.Equal("initial", trace.Observe(5, 100, false));
            Assert.Null(trace.Observe(5, 100, false));
            Assert.Equal("decreased", trace.Observe(5, 80, false));
            Assert.Null(trace.Observe(5, 70, false));
            Assert.Equal("dead", trace.Observe(5, 0, true));
            Assert.Null(trace.Observe(5, 0, true));
            Assert.Equal("initial", trace.Observe(7, 40, false));
            Assert.Equal("decreased", trace.Observe(7, 30, false));
        }

        [Theory]
        [InlineData(true, false, true)]
        [InlineData(true, true, false)]
        [InlineData(false, false, false)]
        [InlineData(false, true, false)]
        public void HudBlendsInOnlyForVisibleBossesOutsideCinematics(bool hasVisibleBoss, bool isWatchingCinematic, bool expected) =>
            Assert.Equal(expected, BossRushHudPolicy.ShouldBlendInHud(hasVisibleBoss, isWatchingCinematic));

        [Theory]
        [InlineData(0, "Broken Vow", "Bulwark")]
        [InlineData(6, "破誓人", "堡壘")]
        [InlineData(7, "背誓人", "壁垒")]
        [InlineData(1, "Serment brisé", "Rempart")]
        public void SurvivingBulwarkReplacesTheExecutionerLabelInSlotZero(int language, string executioner, string bulwark)
        {
            var slots = BossRushHudPolicy.ResolveBarSlots(executionerAlive: false, shieldDetached: true, shieldAlive: true);
            Assert.Equal((-1, 0), slots);
            Assert.Equal(1, BossRushHudPolicy.BarCount(slots));
            var name = BossRushHudPolicy.ResolveBarName(language, slots.ExecutionerSlot == 0, executioner,
                (true, executioner), (false, bulwark));
            Assert.Equal(bulwark, name);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void DetachAndEitherKillOrderYieldOneTwoOneZeroBars(bool executionerDiesFirst)
        {
            Assert.Equal((0, -1), BossRushHudPolicy.ResolveBarSlots(true, false, true));
            Assert.Equal((0, 1), BossRushHudPolicy.ResolveBarSlots(true, true, true));
            Assert.Equal(executionerDiesFirst ? (-1, 0) : (0, -1),
                BossRushHudPolicy.ResolveBarSlots(!executionerDiesFirst, true, executionerDiesFirst));
            Assert.Equal((-1, -1), BossRushHudPolicy.ResolveBarSlots(false, true, false));
        }

        [Fact]
        public void SlotDiagnosticsReportTransitionsButNotRepeatedFrames()
        {
            var none = (-1, -1);
            var body = (0, -1);
            var both = (0, 1);
            var shield = (-1, 0);
            Assert.Equal(0, BossRushHudPolicy.BarCount(none));
            Assert.Equal(1, BossRushHudPolicy.BarCount(body));
            Assert.Equal(2, BossRushHudPolicy.BarCount(both));
            Assert.Equal(1, BossRushHudPolicy.BarCount(shield));
            Assert.Null(BossRushHudPolicy.DescribeSlotChange(both, both));
            Assert.Contains("bars=1->2", BossRushHudPolicy.DescribeSlotChange(body, both));
            Assert.Contains("bars=2->1 executionerSlot=-1 shieldSlot=0", BossRushHudPolicy.DescribeSlotChange(both, shield));
            Assert.Contains("bars=1->1 executionerSlot=0 shieldSlot=-1", BossRushHudPolicy.DescribeSlotChange(shield, body));
            Assert.Contains("bars=1->0", BossRushHudPolicy.DescribeSlotChange(shield, none));
            Assert.Null(BossRushHudPolicy.DescribeSlotChange(none, none));
        }

        [Fact]
        public void AnAttachedShieldAloneDoesNotOccupyASlot() =>
            Assert.Equal((-1, -1), BossRushHudPolicy.ResolveBarSlots(false, false, true));

        [Fact]
        public void BindingEntitySelectionUsesExplicitNewReaderEntities()
        {
            const ulong newBody = 101UL;
            const ulong newShield = 202UL;
            Assert.Equal(newBody, BossRushHudPolicy.SelectBindingEntity(body: true, newBody, newShield));
            Assert.Equal(newShield, BossRushHudPolicy.SelectBindingEntity(body: false, newBody, newShield));
        }
    }
}
