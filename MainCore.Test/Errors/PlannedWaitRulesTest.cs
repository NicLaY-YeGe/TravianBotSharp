using FluentResults;
using MainCore.Enums;
using MainCore.Errors;

namespace MainCore.Test.Errors
{
    // 2026-12-07: what counts as an expected wait (logged as Information) and what stays a warning.
    public class PlannedWaitRulesTest
    {
        private static readonly DateTime Later = new(2026, 12, 7, 18, 0, 0);

        // Skip has a private constructor; its error comes from Skip.Error.
        private static IError SkipMarker() => Skip.Error.Errors[0];

        [Fact]
        public void PrerequisitePair_IsQuiet()
        {
            var errors = new List<IError>
            {
                SkipMarker(),
                UpgradeBuildingError.PrerequisiteBuildingMissing(BuildingEnums.Barracks, 3),
                NextExecuteError.PrerequisiteBuildingInQueue(BuildingEnums.Barracks, 3, Later),
            };
            PlannedWaitRules.IsQuiet(errors).ShouldBeTrue();
        }

        [Fact]
        public void MissingPrerequisite_WithoutQueueEntry_IsNotQuiet()
        {
            var errors = new List<IError>
            {
                SkipMarker(),
                UpgradeBuildingError.PrerequisiteBuildingMissing(BuildingEnums.Barracks, 3),
            };
            PlannedWaitRules.IsQuiet(errors).ShouldBeFalse();
        }

        [Fact]
        public void PlannedWaitError_IsQuiet()
        {
            PlannedWaitRules.IsQuiet(new List<IError> { SkipMarker(), new PlannedWaitError("Raid list: held for Park troops") }).ShouldBeTrue();
        }

        [Fact]
        public void PlannedWaitError_WithARealFailure_IsNotQuiet()
        {
            PlannedWaitRules.IsQuiet(new List<IError> { SkipMarker(), new PlannedWaitError("x"), new Error("boom") }).ShouldBeFalse();
        }

        [Fact]
        public void NoAdventure_IsQuiet()
        {
            PlannedWaitRules.IsQuiet(new List<IError> { SkipMarker(), new NoAdventureError() }).ShouldBeTrue();
        }

        [Fact]
        public void OnlySkip_IsNotQuiet()
        {
            PlannedWaitRules.IsQuiet(new List<IError> { SkipMarker() }).ShouldBeFalse();
        }
    }
}
