using MainCore.UI.Models.Input;
using MainCore.UI.ViewModels.UserControls;

namespace MainCore.UI.Models.Validators
{
    public class VillageSettingInputValidator : AbstractValidator<VillageSettingInput>
    {
        public VillageSettingInputValidator()
        {
            RuleFor(x => x.Tribe.SelectedItem.Tribe)
                .NotEqual(TribeEnums.Any)
                .WithMessage("Tribe should be specific");

            RuleFor(x => x.TrainTroopRepeatTime.Min)
                .LessThanOrEqualTo(x => x.TrainTroopRepeatTime.Max)
                .WithMessage("Minimum next train troop ({PropertyValue}) should be less than maximum next train troop ({ComparisonValue})");
            RuleFor(x => x.TrainTroopRepeatTime.Min)
                .GreaterThanOrEqualTo(0)
                .WithMessage("Minimum next train troop ({PropertyValue}) should be positive number");

            RuleFor(x => x.GreatBarrackAmount.Min)
                .LessThanOrEqualTo(x => x.GreatBarrackAmount.Max)
                .WithMessage("Minimum greatbarrack amount troop ({PropertyValue}) should be less than maximum greatbarrack amount troop ({ComparisonValue})");
            RuleFor(x => x.GreatBarrackAmount.Min)
                .GreaterThanOrEqualTo(0)
                .WithMessage("Minimum greatbarrack amount troop ({PropertyValue}) should be positive number");

            RuleFor(x => x.GreatStableAmount.Min)
                .LessThanOrEqualTo(x => x.GreatStableAmount.Max)
                .WithMessage("Minimum greatstable amount troop ({PropertyValue}) should be less than maximum greatstable amount troop ({ComparisonValue})");
            RuleFor(x => x.GreatStableAmount.Min)
                .GreaterThanOrEqualTo(0)
                .WithMessage("Minimum greatstable amount troop ({PropertyValue}) should be positive number");

            RuleFor(x => x.GreatBarrackRepeatTime.Min)
                .LessThanOrEqualTo(x => x.GreatBarrackRepeatTime.Max)
                .WithMessage("Minimum greatbarrack next visit ({PropertyValue}) should be less than maximum greatbarrack next visit ({ComparisonValue})");
            RuleFor(x => x.GreatBarrackRepeatTime.Min)
                .GreaterThanOrEqualTo(0)
                .WithMessage("Minimum greatbarrack next visit ({PropertyValue}) should be positive number (0 = use the general time)");

            RuleFor(x => x.GreatStableRepeatTime.Min)
                .LessThanOrEqualTo(x => x.GreatStableRepeatTime.Max)
                .WithMessage("Minimum greatstable next visit ({PropertyValue}) should be less than maximum greatstable next visit ({ComparisonValue})");
            RuleFor(x => x.GreatStableRepeatTime.Min)
                .GreaterThanOrEqualTo(0)
                .WithMessage("Minimum greatstable next visit ({PropertyValue}) should be positive number (0 = use the general time)");

            // 2026-10-30: queue horizon per building (min = "at least", max = "fill up to"; 0/0 = off).
            RuleFor(x => x).Custom((input, context) =>
            {
                var horizons = new (string Name, RangeInputViewModel Horizon)[]
                {
                    ("barracks", input.BarrackHorizon),
                    ("stable", input.StableHorizon),
                    ("workshop", input.WorkshopHorizon),
                    ("great barracks", input.GreatBarrackHorizon),
                    ("great stable", input.GreatStableHorizon),
                };
                foreach (var (name, horizon) in horizons)
                {
                    var (min, target) = horizon.Get();
                    if (min < 0 || target < 0 || min > target)
                        context.AddFailure($"{name} queue horizon: 'at least' ({min}) should be 0 or more and not above 'fill up to' ({target})");
                }
            });

            // 2026-11-13: share mode needs a construction reserve (otherwise it would spend the whole stock).
            RuleFor(x => x).Custom((input, context) =>
            {
                if (!input.TrainShareEnable) return;
                if (input.ConstructionReservePercent.Get() <= 0)
                    context.AddFailure("share-based training: set the construction reserve above 0 (it decides what counts as 'above the reserve')");
                var rows = input.InfantryShares.AllRows.Concat(input.CavalryShares.AllRows).Concat(input.SiegeShares.AllRows);
                if (rows.Any(x => x.Weight.Get() < 0))
                    context.AddFailure("share-based training: a weight cannot be negative");
            });

            // 2026-12-06: park troops before sleep / offline hours - a usable setting when the switch is on.
            RuleFor(x => x).Custom((input, context) =>
            {
                if (!input.ParkTroopsEnable) return;
                if (input.ParkTroopSlots.Get() == 0)
                    context.AddFailure("park troops: tick at least one troop type");
                if (input.ParkTroopsTargetX.Get() == 0 && input.ParkTroopsTargetY.Get() == 0)
                    context.AddFailure("park troops: give the coordinate of the oasis ((0|0) counts as not given)");
                var leadMin = input.ParkTroopsLeadMinMinutes.Get();
                var leadMax = input.ParkTroopsLeadMaxMinutes.Get();
                if (leadMin < 1 || leadMin > leadMax)
                    context.AddFailure($"park troops: the lead before sleep / offline hours ({leadMin}-{leadMax} min) should start at 1 or more and not end below the start");
                var holdMin = input.ParkTroopsOasisHoldMinMinutes.Get();
                var holdMax = input.ParkTroopsOasisHoldMaxMinutes.Get();
                if (holdMin < 0 || holdMin > holdMax)
                    context.AddFailure($"park troops: the Oasis scout / Raid list hold ({holdMin}-{holdMax} min before the send) should start at 0 or more and not end below the start");
            });

            // 2026-10-27: per-troop rows (amount and interval).
            RuleFor(x => x).Custom((input, context) =>
            {
                var groups = new (string Name, TroopSlotsViewModel Slots)[]
                {
                    ("infantry", input.InfantrySlots),
                    ("cavalry", input.CavalrySlots),
                    ("siege", input.SiegeSlots),
                };
                foreach (var (name, slots) in groups)
                {
                    foreach (var row in slots.Items)
                    {
                        var (amountMin, amountMax) = row.Amount.Get();
                        var (timeMin, timeMax) = row.Time.Get();
                        if (amountMin < 0 || amountMax < 0 || amountMin > amountMax)
                            context.AddFailure($"{name} {row.Name}: minimum amount ({amountMin}) should be 0 or more and not above the maximum ({amountMax})");
                        if (timeMin < 0 || timeMax < 0 || timeMin > timeMax)
                            context.AddFailure($"{name} {row.Name}: minimum time ({timeMin}) should be 0 or more and not above the maximum ({timeMax}) (0 = use the general time)");
                    }
                }
            });
        }
    }
}