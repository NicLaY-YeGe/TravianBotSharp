namespace MainCore.Enums
{
    public enum VillageSettingEnums
    {
        // Building
        UseHeroResourceForBuilding = 1,

        ApplyRomanQueueLogicWhenBuilding,
        UseSpecialUpgrade,

        // Complete now
        CompleteImmediately,

        // General
        Tribe,

        // Train troop
        TrainTroopEnable,

        TrainTroopRepeatTimeMin,
        TrainTroopRepeatTimeMax,
        TrainWhenLowResource,

        BarrackTroop,
        BarrackAmountMin,
        BarrackAmountMax,

        StableTroop,
        StableAmountMin,
        StableAmountMax,

        GreatBarrackTroop,
        GreatBarrackAmountMin,
        GreatBarrackAmountMax,

        GreatStableTroop,
        GreatStableAmountMin,
        GreatStableAmountMax,

        WorkshopTroop,
        WorkshopAmountMin,
        WorkshopAmountMax,

        // NPC
        AutoNPCEnable,

        AutoNPCOverflow,
        AutoNPCGranaryPercent,
        AutoNPCWood,
        AutoNPCClay,
        AutoNPCIron,
        AutoNPCCrop,

        // Refresh
        AutoRefreshEnable,

        AutoRefreshMin,
        AutoRefreshMax,

        // Claim quest
        AutoClaimQuestEnable,

        CompleteImmediatelyTime,

        // NPC trigger direction
        AutoNPCReverse,

        // Auto send crop between own villages
        // Put this on the village that should RECEIVE crop when it's running low
        AutoSendCropEnable,

        AutoSendCropGranaryPercent,

        // Put this on villages that are allowed to SEND crop away to help others
        AutoSendCropSourceEnable,

        AutoSendCropReservePercent,

        // Auto balance resources between own villages to prevent warehouse/granary overflow.
        // A village with this on will both send away resources it's about to waste, and
        // accept resources from other villages that have room for them.
        AutoBalanceEnable,

        // Send away the surplus once a resource reaches this % of its warehouse/granary capacity.
        AutoBalanceOverflowPercent,

        // When sending, drain the resource down to this % instead of just the bare minimum,
        // so it doesn't trigger again a few minutes later.
        AutoBalanceTargetPercent,

        // Dodge: when this village comes under attack, move the chosen troop slot's full
        // stack to the nearest own village as reinforcement, then bring it back later.
        DodgeEnable,

        // Which troop slot to dodge with, 1-10 (tribe-relative order, same order shown in
        // the barracks / rally point "send troops" screen).
        DodgeTroopSlot,

        // Auto-queue smithy (weapon/armor) upgrades for one chosen troop type.
        SmithyUpgradeEnable,

        // 1-10, tribe-relative order (same order shown in the barracks/rally point).
        SmithyUpgradeTroopSlot,

        // Unix timestamp (seconds) for when the currently-running smithy research finishes.
        // Set automatically when one is detected in progress, so we don't need to revisit
        // the Smithy until it's actually over. 0 = none known.
        SmithyUpgradeBusyUntilUnixTime,

        // Auto-demolish a specific building and rebuild something else in its place.
        DemolishEnable,

        // The building's slot/location number (19-40 typically) to demolish - matches the
        // exact value Travian itself uses in the demolish dropdown, so there's no ambiguity
        // even when several buildings of the same type exist.
        DemolishSourceLocation,

        // What to build at that same location afterwards. Stored as the underlying int
        // value of BuildingEnums.
        DemolishTargetBuildingType,

        // This village will request resource top-ups from the configured hammer village
        // when it's short on wood/clay/iron/crop for its current build job.
        SupplyFromHammerEnable,

        // Fill this village's warehouse AND granary up to this % using hammer village supply.
        SupplyFromHammerTargetPercent,

        // Automatically hold a Small Celebration in the Town Hall whenever resources allow.
        SmallCelebrationEnable,

        // Unix timestamp (seconds) for when the currently-running celebration finishes.
        // Set automatically when one is detected in progress, so we don't need to revisit
        // the Town Hall until it's actually over. 0 = none known.
        SmallCelebrationBusyUntilUnixTime,

        // This village sends its own overflow (wood/clay/iron/crop above the chosen %) to
        // the configured hammer village, to speed up its troop production.
        OverflowToHammerEnable,

        // Send away the surplus once a resource reaches this % of its warehouse/granary
        // capacity in THIS (side) village.
        OverflowToHammerPercent,

        // NOTE: new members must always be appended at the end - VillageSetting.Setting is
        // stored as this enum's underlying int, so inserting/reordering/removing a member
        // would silently corrupt every existing account's stored settings (see CLAUDE.md).

        // Dodge (2026-08-13, evolved from a single-slot reinforcement into a multi-slot
        // ATTACK-type send): when this village is attacked, send the checked troop slots as
        // an attack to a fixed target coordinate shortly before impact, then cancel it within
        // Travian's 90-second cancellation window. DodgeTroopSlot (above) is no longer read by
        // this feature - kept in place only so existing enum numbering doesn't shift.
        DodgeTroopSlotsMask,

        DodgeTargetX,
        DodgeTargetY,

        // Seconds before the incoming attack lands to send the dodge movement.
        DodgeSendSecondsBeforeImpact,

        // Seconds after sending to click cancel - must stay under Travian's 90s window.
        DodgeRecallSecondsAfterSend,

        // Auto Settle (2026-08-12/13): train settlers/chieftains in this village's
        // Residence/Palace and, once 3 are ready and the 750-each founding cost is covered,
        // found a new village at a fixed target coordinate. Missing resources are pulled
        // on-demand from every other village on the account (see NeedExpansion* below and
        // SupplyForSettleTask).
        AutoSettleEnable,

        AutoSettleTargetX,
        AutoSettleTargetY,

        // % of THIS village's own warehouse/granary capacity to keep in reserve when a
        // sibling village asks for expansion resources - mirrors AutoBalanceTargetPercent's
        // role, but for the settle "on-demand pull" mechanism instead of the always-on
        // AutoBalance one.
        ExpansionSupplyReservePercent,

        // Per-resource "how much more THIS village still needs" snapshot for settler
        // training / the founding cost, written by AutoSettleTask and read by
        // SupplyForSettleTask on every other village. 0 = nothing currently needed.
        NeedExpansionWood,

        NeedExpansionClay,
        NeedExpansionIron,
        NeedExpansionCrop,

        // Bot-maintained, authoritative count of settlers currently idle/ready in THIS
        // village for Auto Settle (2026-08-18 fix). Deliberately NOT re-derived from
        // TrainTroopParser.GetPresentAmount on every run - that HTML read is an unverified
        // guess (see its own comment) and was found to misreport the count, which let
        // AutoSettleTask skip straight to founding without ever having trained settlers, and
        // separately made it keep retrying "found village" after a coordinate was already
        // settled. Instead AutoSettleTask increments this itself right after a confirmed
        // TrainSettlerCommand success (by the exact trainNow amount it just requested - no
        // parsing involved) and resets it to 0 right after a confirmed successful founding.
        AutoSettleSettlersReady,

        // 2026-09-12: opt-out toggle for ApplyBuildTemplateTask (was hardcoded always-on,
        // see that task's own comment). Added at the END of the enum (never insert in the
        // middle - some settings stores key by ordinal, and this keeps existing saved rows
        // for every other setting intact regardless). A village that has never explicitly
        // saved this setting has NO row for it at all - ApplyBuildTemplateTask.CanStart treats
        // that "row missing" case as enabled (see its own comment), and VillageSettingInput's
        // loader defaults an unset row to 1/checked, so the checkbox and the task agree on
        // "on unless a village explicitly turned it off".
        AutoApplyBuildTemplateEnable,

        // Tier 2 of hero revival's 3-tier fallback (2026-09-12, see HeroReviveTask): mirrors
        // NeedExpansion*/ExpansionSupplyReservePercent exactly, but for "this village's hero
        // is dead and short these amounts to revive" instead of settler/founding cost. Written
        // by HeroReviveTask on the hero's HOME village, read by SupplyForReviveTask on every
        // other village. 0 = nothing currently needed.
        NeedReviveWood,
        NeedReviveClay,
        NeedReviveIron,
        NeedReviveCrop,

        // % of THIS village's own warehouse/granary capacity to keep in reserve when a
        // sibling's hero-revival request comes in - same role as ExpansionSupplyReservePercent.
        ReviveSupplyReservePercent,

        // Bot-maintained counter (HeroReviveTask): consecutive cycles this village's hero has
        // been dead with sibling supply requests outstanding but not yet fully delivered.
        // Gates tier 3 (NPC trade, costs gold) - only escalates once siblings have had a few
        // cycles' fair chance to actually deliver. Reset to 0 once the gap closes (bag +
        // siblings caught up, or the hero revived).
        ReviveWaitingCycles,

        // Oasis Scout (2026-09-15): scans /report/surrounding for nearby oasis coordinates,
        // opens each on the map, and sends the hero alone (if the estimated animal power is
        // low enough) or a configured troop slot (if empty).
        EnableOasisScout,

        OasisScoutMaxDistance,
        OasisScoutIntervalMin,
        OasisScoutIntervalMax,
        OasisScoutTroopSlot,
        OasisScoutMinTroops,
        OasisScoutMaxTroops,
        OasisScoutHeroPowerThreshold,

        // Trap (Trapper building, gid=36) auto-build (2026-09-22): tops up traps the same way
        // TrainTroopTask tops up units - target a random Min-Max amount per run, capped by
        // however many traps the building's CURRENT level still has room for (TrapParser reads
        // both "you currently have N traps" and the level's "maximum possible" line), and
        // further capped by TrainWhenLowResource exactly like Barrack/Stable/etc do (shared
        // setting, not duplicated here - see BuildTrapsCommand). RepeatTimeMin/Max are minutes
        // (same *60-to-seconds convention as TrainTroopRepeatTimeMin/Max).
        TrapEnable,
        TrapAmountMin,
        TrapAmountMax,
        TrapRepeatTimeMin,
        TrapRepeatTimeMax,

        // Crop oasis scan (2026-09-24, user request): one-shot, manually-triggered scan that
        // walks outward from CenterX/CenterY up to MaxDistance fields, opening every tile on the
        // map and logging "Abandoned valley" oases with >= MinCroplands to a CSV (see
        // CropOasisScanTask). GapMin/MaxSeconds is the pacing between individual tile checks -
        // NOT minutes like TrapRepeatTime, seconds like RaidListSendGapMin/MaxSeconds. Enable is
        // a one-shot trigger checkbox (same pattern as CompleteImmediately/TrainTroopEnable in
        // SaveVillageSettingCommand) - ticking it queues the scan; the task removes itself from
        // the queue on completion (see CropOasisScanTask), it does not auto-untick the setting.
        CropScanEnable,
        CropScanCenterX,
        CropScanCenterY,
        CropScanMaxDistance,
        CropScanMinCroplands,
        CropScanGapMinSeconds,
        CropScanGapMaxSeconds,

        // Defend + donate (2026-09-27, user request): when the village is under attack, spend
        // whatever resources sit ABOVE the Cranny/Hideout protected amount on training the
        // tribe's cheapest (T1) troop via Barracks, then donate any still-remaining excess to
        // the alliance's Recruitment bonus - all finished at least 60s before the attack
        // lands. Only an on/off toggle: troop choice (always T1), bonus choice (always
        // Recruitment) and the 60s deadline are fixed by explicit user choice, not
        // per-village-configurable. See DefendDonateTask.
        DefendDonateEnable,

        // 2026-10-23: also dodge incoming RAIDS (Rally Point class "inRaid", "X raids Y"). Off by
        // default: raids are frequent and low-risk, attacks are always dodged. Defend (train +
        // donate) reacts to both attacks and raids. Appended last so existing numbering is unchanged.
        DodgeRaidEnable,

        // 2026-10-26: troop training. ConstructionFirst = while a build plan waits for resources the
        // village trains no troops (default 0 = troops first, the old behaviour). <Building>RepeatTime
        // Min/Max (minutes) = the EARLIEST the building is visited again after a batch, even if its
        // queue ends sooner; 0/0 = use TrainTroopRepeatTimeMin/Max.
        ConstructionFirst,
        BarrackRepeatTimeMin,
        BarrackRepeatTimeMax,
        StableRepeatTimeMin,
        StableRepeatTimeMax,
        GreatBarrackRepeatTimeMin,
        GreatBarrackRepeatTimeMax,
        GreatStableRepeatTimeMin,
        GreatStableRepeatTimeMax,
        WorkshopRepeatTimeMin,
        WorkshopRepeatTimeMax,

        // 2026-10-27, user decision: every troop has its own amount (min-max) and its own "not again
        // before" interval in minutes (0/0 = no own interval: the building's old interval, then the general
        // TrainTroopRepeatTime). Slot N = the Nth troop of the building's list for the village tribe
        // (Infantry = Barracks, Cavalry = Stable, Siege = Workshop; see TrainTroopSlots). A slot is
        // active when its AmountMax > 0. The old per-building single-troop settings (BarrackTroop...)
        // still work for the Great Barracks/Great Stable and as a fallback for configs saved before this.
        TrainInfantry1AmountMin,
        TrainInfantry1AmountMax,
        TrainInfantry1RepeatMin,
        TrainInfantry1RepeatMax,
        TrainInfantry2AmountMin,
        TrainInfantry2AmountMax,
        TrainInfantry2RepeatMin,
        TrainInfantry2RepeatMax,
        TrainInfantry3AmountMin,
        TrainInfantry3AmountMax,
        TrainInfantry3RepeatMin,
        TrainInfantry3RepeatMax,
        TrainInfantry4AmountMin,
        TrainInfantry4AmountMax,
        TrainInfantry4RepeatMin,
        TrainInfantry4RepeatMax,
        TrainCavalry1AmountMin,
        TrainCavalry1AmountMax,
        TrainCavalry1RepeatMin,
        TrainCavalry1RepeatMax,
        TrainCavalry2AmountMin,
        TrainCavalry2AmountMax,
        TrainCavalry2RepeatMin,
        TrainCavalry2RepeatMax,
        TrainCavalry3AmountMin,
        TrainCavalry3AmountMax,
        TrainCavalry3RepeatMin,
        TrainCavalry3RepeatMax,
        TrainCavalry4AmountMin,
        TrainCavalry4AmountMax,
        TrainCavalry4RepeatMin,
        TrainCavalry4RepeatMax,
        TrainSiege1AmountMin,
        TrainSiege1AmountMax,
        TrainSiege1RepeatMin,
        TrainSiege1RepeatMax,
        TrainSiege2AmountMin,
        TrainSiege2AmountMax,
        TrainSiege2RepeatMin,
        TrainSiege2RepeatMax,

        // 2026-10-30, user decision: keep every training building's queue filled AHEAD of time (see
        // QueueHorizonRules). <Building>HorizonMin = "at least" (minutes the queue should still hold when the
        // bot comes back), <Building>HorizonTarget = "fill up to" (minutes of work after a visit); 0 = off for
        // that building (the old queue-end behaviour). TrainUseNpc / TrainUseHeroResource: when a batch costs
        // more than the village holds, make up the difference by an NPC trade (gold) and then from the hero's
        // inventory (never below the account's HeroResourceReserve). Appended last on purpose (numbering).
        BarrackHorizonMin,
        BarrackHorizonTarget,
        StableHorizonMin,
        StableHorizonTarget,
        GreatBarrackHorizonMin,
        GreatBarrackHorizonTarget,
        GreatStableHorizonMin,
        GreatStableHorizonTarget,
        WorkshopHorizonMin,
        WorkshopHorizonTarget,
        TrainUseNpc,
        TrainUseHeroResource,

        // 2026-11-02, user decision: oases WITH animals can also be attacked by plain troops, not only by the hero.
        // Own slot/amount (slot 0 = off) and an optional ceiling for the estimated animal power (0 = no ceiling).
        // Appended last on purpose (numbering).
        OasisScoutAnimalTroopSlot,
        OasisScoutAnimalMinTroops,
        OasisScoutAnimalMaxTroops,
        OasisScoutAnimalMaxPower,

        // 2026-11-07, user decision: troop training keeps a reserve for construction. Percent of the storage
        // capacity (Warehouse for wood/clay/iron, Granary for crop) that training may not touch; the floor is
        // never below the cost of the next building either (ConstructionReserveRules). 0 = off (default).
        // Appended last on purpose (numbering).
        ConstructionReservePercent,

        // 2026-11-10, user decision: buy crop on the Marketplace "Buy" tab when the granary runs low (BuyCropTask).
        // Independent of the NPC exchange. Trigger = crop (plus crop already on its way) below BuyCropGranaryPercent of
        // the Granary; it buys until BuyCropTargetPercent; offers further away than BuyCropMaxMinutes are ignored
        // (0 = no limit). Appended last on purpose (numbering).
        BuyCropEnable,
        BuyCropGranaryPercent,
        BuyCropTargetPercent,
        BuyCropMaxMinutes,

        // 2026-11-13, user decision: SHARE-BASED troop training, a separate mode next to the old TrainTroopTask (ShareTrainTask).
        // TrainShareEnable = the mode switch (1 = ShareTrainTask trains this village and TrainTroopTask is off; 0 = the old
        // behaviour, all old settings stay untouched). TrainShare<Infantry|Cavalry|Siege><slot> = weight of that slot's troop
        // (0 = not trained in this mode). TrainShareTriggerPercent = train when the stock above the construction reserve is
        // worth this much of the storage capacity; TrainShareQueueMaxMinutes = a building's queue is never filled beyond this
        // (0 = no ceiling). Appended last on purpose (numbering).
        TrainShareEnable,
        TrainShareInfantry1,
        TrainShareInfantry2,
        TrainShareInfantry3,
        TrainShareInfantry4,
        TrainShareCavalry1,
        TrainShareCavalry2,
        TrainShareCavalry3,
        TrainShareCavalry4,
        TrainShareSiege1,
        TrainShareSiege2,
        TrainShareTriggerPercent,
        TrainShareQueueMaxMinutes,

        // 2026-11-19, user decision: FLEXIBLE build order. When the first job of the build list has to wait longer than
        // FlexibleBuildOrderWaitMinutes for its resources, UpgradeBuildingTask looks at the jobs behind it and builds the first one
        // the village can pay for right now (own stock plus the hero inventory when UseHeroResourceForBuilding is on). The lead
        // job keeps its place in the list. Off by default; ignored while the Roman queue logic is on. Appended last on purpose
        // (numbering).
        FlexibleBuildOrderEnable,
        FlexibleBuildOrderWaitMinutes,

        // 2026-12-06, user request: PARK troops before the bot goes away (ParkTroopsTask). ParkTroopsLeadMin/MaxMinutes before the
        // Sleep task starts or before the account's offline hours begin (OnlineHoursMask), the troops of the ticked slots
        // (ParkTroopsSlotsMask, bit slot-1, slots 1-10, same convention as DodgeTroopSlotsMask) are sent as a raid to the
        // unoccupied oasis at (ParkTroopsTargetX|ParkTroopsTargetY) and walk home by themselves. (0|0) = not given. Appended
        // last on purpose (numbering).
        ParkTroopsEnable,
        ParkTroopsSlotsMask,
        ParkTroopsTargetX,
        ParkTroopsTargetY,
        ParkTroopsLeadMinMinutes,
        ParkTroopsLeadMaxMinutes,

        // 2026-12-09, user request: how long BEFORE the park send Oasis scout of the same village is held (random value between
        // min and max per away moment, minutes before the send time; 0 = held only from the send time on). Defaults 30 / 45 =
        // the former constants. Appended last on purpose (numbering).
        ParkTroopsOasisHoldMinMinutes,
        ParkTroopsOasisHoldMaxMinutes,

        // 2026-12-13, user request: per-village construction PAUSE (Build tab button). 1 = UpgradeBuildingTask builds nothing in this
        // village (jobs stay in the list, the construction reserve is released); 0 = normal. Appended last on purpose (numbering).
        BuildingPaused,
    }
}