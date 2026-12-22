using System.Reflection;
using HarmonyLib;
using Mafi;
using Mafi.Core;
using Mafi.Core.Buildings.Mine;
using Mafi.Core.Buildings.VehicleDepots;
using Mafi.Core.Entities;
using Mafi.Core.Syncers;
using Mafi.Localization;
using Mafi.Unity.Ui;
using Mafi.Unity.Ui.Library;
using Mafi.Unity.Ui.Library.Inspectors;
using Mafi.Unity.UiToolkit;
using Mafi.Unity.UiToolkit.Component;
using Mafi.Unity.UiToolkit.Library;

namespace BucketWheelExcavator;

/// <summary>What a slot of a station is doing.</summary>
internal enum BweSlotState { NoSubstation, NotReady, NoPower, NoExcavator, Vacant, Unassigned, Leaving, Dismantling, NoRoom, Idle, Working }

internal static class BweUi {
    internal static void Apply(Harmony harmony) {
        System.Type inspector = System.Type.GetType("Mafi.Unity.Ui.Inspectors.MineTowerInspector, Mafi.Unity", throwOnError: true);
        ConstructorInfo ctor = AccessTools.GetDeclaredConstructors(inspector)[0];
        harmony.Patch(ctor, postfix: new HarmonyMethod(typeof(BweUi), nameof(AddSlots)));
        inspector = System.Type.GetType("Mafi.Unity.Ui.Inspectors.VehicleDepotInspector, Mafi.Unity", throwOnError: true);
        ctor = AccessTools.GetDeclaredConstructors(inspector)[0];
        harmony.Patch(ctor, postfix: new HarmonyMethod(typeof(BweUi), nameof(AddParts)));
    }

    /// <summary>A vehicle depot with parts of excavators: what to do with them.</summary>
    private static void AddParts(BaseInspector<VehicleDepot> __instance) {
        BaseInspector<VehicleDepot> window = __instance;
        var count = new Label();
        var recycle = new ButtonText(Button.General, BweStrings.Recycle.AsFormatted, () => window.ScheduleCommand(new BweCommand(window.Entity, BweAction.Recycle)));
        recycle.Tooltip(BweStrings.RecycleTooltip.AsFormatted);
        PanelWithHeader panel = window.AddPanelWithHeader(new Row(4.pt()) { count.FlexGrow(1f), recycle });
        panel.Header.Add(new Label(BweStrings.PartsName).FontBold());
        window.Observe(() => window.Entity is VehicleDepot depot ? BweDepots.PartsIn(depot) : 0).Do(parts => {
            panel.Visible(parts > 0);
            count.Value(BweStrings.PartsHere.Format($"{parts} / {BwePad.Parts}"));
        });
    }

    /// <summary>The station opens the window of the vanilla mine tower; a panel with the slots and the pad comes on top of it.</summary>
    private static void AddSlots(BaseInspector<MineTower> __instance) {
        BaseInspector<MineTower> window = __instance;
        BweStation station() => window.Entity as BweStation;
        var slots = new Row(2.pt());
        for (int i = 0; i < BweStationProto.Slots; i++) {
            int slot = i;
            var status = new StatusDisplay();
            status.FixedDoubleLine();
            ButtonText button(LocStr text, BweAction action) => new ButtonText(Button.General, text.AsFormatted, () => {
                if (station() is BweStation own) window.ScheduleCommand(new BweCommand(own, action, slot));
            });
            ButtonText takeApart = button(BweStrings.TakeApart, BweAction.TakeApart), keep = button(BweStrings.Keep, BweAction.Keep),
                assemble = button(BweStrings.Assemble, BweAction.Assemble);
            takeApart.Tooltip(BweStrings.TakeApartTooltip.AsFormatted);
            assemble.Tooltip(BweStrings.AssembleTooltip.AsFormatted);
            var cable = new Label().TextCenterMiddle();
            cable.Tooltip(BweStrings.CableTooltip.AsFormatted);
            var column = new Column(1.pt()) { status, cable, takeApart, keep, assemble };
            column.AlignItemsStretch();
            slots.Add(column.FlexGrow(1f, Percent.FromRatio(1, BweStationProto.Slots)));
            window.Observe(() => station()?.StateOf(slot) ?? BweSlotState.NoSubstation).Observe(() => station()?.SubstationAt(slot) != null).Do((s, powered) => {
                Show(status, s);
                takeApart.Visible(s is BweSlotState.NoPower or BweSlotState.Unassigned or BweSlotState.NoRoom or BweSlotState.Idle or BweSlotState.Working);
                keep.Visible(s == BweSlotState.Dismantling && powered);
                assemble.Visible(s == BweSlotState.Vacant);
            });
            window.Observe(() => station()?.DistanceOf(slot) ?? -1).Do(distance => {
                cable.Visible(distance >= 0);
                if (distance >= 0) cable.Value(BweStrings.Cable.Format(distance.ToString(), (station()?.Prototype.Reach.Value ?? 0).ToString()));
            });
        }
        var pad = new StatusDisplay();
        pad.TextCenterMiddle();
        bool updating = false;
        Dropdown<VehicleDepotBase> depots = new Dropdown<VehicleDepotBase>((depot, _, _) => new Label(depot.GetTitle().AsLoc()))
            .IncludeClearOption(BweStrings.NearestDepot.AsFormatted)
            .OnValueChanged((depot, _) => {
                if (!updating && station() is BweStation own) window.ScheduleCommand(new BweCommand(own, BweAction.ChooseDepot, depot?.Id.Value ?? 0));
            });
        var depotRow = new Row(4.pt()) { new Label(BweStrings.Depot).Tooltip(BweStrings.DepotTooltip.AsFormatted), depots.FlexGrow(1f) };
        window.ObserveEnumerable(() => station() is BweStation own ? BweDepots.All(own.Context) : System.Linq.Enumerable.Empty<VehicleDepotBase>())
            .Observe(() => station()?.Returns.Chosen).Do((all, chosen) => {
                updating = true;
                depots.SetOptions(all);
                depots.SetValue(chosen);
                updating = false;
            });
        var removal = new StatusDisplay();
        removal.TextCenterMiddle();
        var stay = new ButtonText(Button.General, BweStrings.CancelRemoval.AsFormatted, () => {
            if (station() is BweStation own) window.ScheduleCommand(new BweCommand(own, BweAction.CancelRemoval));
        });
        var removalRow = new Row(4.pt()) { removal.FlexGrow(1f), stay };
        window.Observe(() => station()?.IsBeingRemoved ?? false).Observe(() => station()?.HasSubstations ?? false).Do((removed, first) => {
            removalRow.Visible(removed);
            removal.As(first ? BweStrings.RemovalSubstations : BweStrings.RemovalExcavators, DisplayState.Warning);
        });
        PanelWithHeader panel = window.AddPanelWithHeader(removalRow, slots, pad.MarginTop(2.pt()), depotRow.MarginTop(2.pt()));
        panel.Header.Add(new Label(BweStrings.Slots).Tooltip(BweStrings.SlotsTooltip).FontBold());
        panel.SendToBack();         // first in the column
        window.Observe(() => station() != null).Do(own => panel.Visible(own));
        window.Observe(() => station()?.Pad.IsWanted ?? false).Observe(() => station()?.Pad.IsReturning ?? false).Observe(() => station()?.Pad.Delivered ?? 0)
            .Observe(() => station() is BweStation own ? own.IsCraneWithoutPower ? -1f : own.Pad.Progress : 0f).Observe(() => station()?.Returns.Depot != null)
            .Do((wanted, returning, parts, progress, hasDepot) => {
                pad.Visible(wanted || returning);
                if (returning && progress > 0f) pad.As(Percent.FromFloat(1f - progress), BweStrings.Disassembly, DisplayState.Warning);
                else if (returning && !hasDepot) pad.As(BweStrings.NoDepot, DisplayState.Danger);
                else if (returning) pad.As(BweStrings.PartsLeft.Format(parts.ToString()), DisplayState.Warning);
                else if (progress < 0f) pad.AsNoPower();
                else if (parts == BwePad.Parts) pad.As(Percent.FromFloat(progress), BweStrings.Assembly, DisplayState.Positive);
                else pad.As(BweStrings.Parts.Format($"{parts} / {BwePad.Parts}"), DisplayState.Important);
            });
    }

    internal static void Show(StatusDisplay display, BweSlotState state) {
        switch (state) {
            case BweSlotState.NoSubstation: display.As(BweStrings.NoSubstation, DisplayState.Inactive); break;
            case BweSlotState.NotReady: display.EmptyStatus(); break;
            case BweSlotState.NoPower: display.AsNoPower(); break;
            case BweSlotState.NoExcavator: display.As(BweStrings.NoExcavator, DisplayState.Important); break;
            case BweSlotState.Vacant: display.As(BweStrings.Vacant, DisplayState.Inactive); break;
            case BweSlotState.Dismantling: display.As(BweStrings.Dismantling, DisplayState.Warning); break;
            case BweSlotState.Unassigned: display.As(BweStrings.Unassigned, DisplayState.Inactive); break;
            case BweSlotState.Leaving: display.As(BweStrings.Leaving, DisplayState.Warning); break;
            case BweSlotState.NoRoom: display.As(BweStrings.NoRoom, DisplayState.Warning); break;
            case BweSlotState.Idle: display.AsIdle(); break;
            case BweSlotState.Working: display.AsWorking(); break;
        }
    }
}

/// <summary>The window of a substation. The game finds it by its type.</summary>
public sealed class BweSubstationInspector : BaseInspector<BweSubstation> {
    public BweSubstationInspector(UiContext context) : base(context) {
        this.Observe(() => Entity.State).Do(state => BweUi.Show(Status, state));
    }
}
