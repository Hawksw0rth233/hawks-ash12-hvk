using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Spt.Mod;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Services.Items;
using SPTarkov.Server.Core.Services.Modding.Custom;

namespace Hawks.Ash12Hvk;

public record ModMetadata : IModMetadata
{
    public string ModGuid { get; init; } = HvkIds.Mod;
    public string Name { get; init; } = "Hawks's ASh-12 HVK";
    public string Author { get; init; } = "Hawks";
    public List<string>? Contributors { get; init; }
    public SemanticVersioning.Version Version { get; init; } = new("0.1.1");
    public SemanticVersioning.Range SptVersion { get; init; } = new("~4.1.6");
    public List<string>? Incompatibilities { get; init; }
    public Dictionary<string, SemanticVersioning.Range>? ModDependencies { get; init; }
    public string? Url { get; init; }
    public string License { get; init; } = "Third-party game assets excluded";
    public bool HasPrepatcher { get; init; }
}

[Injectable(TypePriority = OnLoadOrder.TraderRegistration - 1)]
public sealed class HvkMod(CustomItemService customItems, TemplateTable templates) : IOnLoad
{
    public Task OnLoadAsync(CancellationToken cancellationToken)
    {
        var donor = templates.Items[HvkIds.Handguard];
        var weapon = templates.Items[HvkIds.Weapon].Properties!;
        var donorEntry = templates.Handbook.Items.Single(entry => entry.Id == HvkIds.Handguard);
        var price = donorEntry.Price ?? throw new InvalidDataException("ASh-12 handguard has no handbook price.");
        var result = customItems.CreateItemFromClone(new NewItemFromCloneDetails
        {
            ItemTplToClone = HvkIds.Handguard,
            NewId = HvkIds.Kit,
            NewItemName = "handguard_hawks_ash12_hvk_dual",
            ParentId = donor.Parent,
            HandbookParentId = donorEntry.ParentId,
            HandbookPriceRoubles = price,
            FleaPriceRoubles = price,
            AddToHandbook = true,
            AddToFleaPriceDb = true,
            AddToWeaponShelf = false,
            Locales = new()
            {
                ["en"] = new LocaleDetails
                {
                    Name = "ASh-12 HVK double-shot barrel kit", ShortName = "HVK",
                    Description = "A handguard and two-barrel assembly for the ASh-12. The kit feeds both chambers from the rifle's detachable magazine.",
                },
                ["ch"] = new LocaleDetails
                {
                    Name = "ASh-12 HVK双发枪管套件", ShortName = "HVK",
                    Description = "ASh-12 专用护木与双枪管总成。两个枪膛均由武器原有的可拆卸弹匣供弹。",
                },
                ["jp"] = new LocaleDetails
                {
                    Name = "ASh-12 HVK ダブルショットバレルキット", ShortName = "HVK",
                    Description = "ASh-12専用のハンドガードと二連銃身のセット。着脱式マガジンから両方の薬室に給弾する。",
                },
            },
        });
        if (!result.Success)
            throw new InvalidDataException(string.Join(", ", result.Errors));

        var kit = templates.Items[HvkIds.Kit].Properties!;
        kit.Prefab = kit.Prefab! with { Path = "hawks_ash12_hvk.bundle" };
        kit.CanSellOnRagfair = true;
        kit.Recoil = 25;
        kit.Ergonomics = (kit.Ergonomics ?? 0) - 8;
        kit.Weight = (kit.Weight ?? 0) + 0.75;
        var upperChamber = weapon.Chambers!.Single();
        // Store the lower round on the modular kit in the native item tree.
        var lowerChamber = upperChamber with
        {
            Id = HvkIds.LowerChamberId,
            Parent = HvkIds.Kit,
            Name = HvkIds.LowerChamberSlot,
        };
        var foregrip = kit.Slots!.Single() with { Id = HvkIds.ForegripSlotId, Parent = HvkIds.Kit };
        kit.Slots = [foregrip, lowerChamber];
        var handguardSlot = weapon.Slots!.Single(slot => slot.Name == HvkIds.HandguardSlot);
        foreach (var filter in handguardSlot.Properties!.Filters!)
        {
            if (filter.Filter!.Contains(HvkIds.Handguard))
                filter.Filter.Add(HvkIds.Kit);
        }

        return Task.CompletedTask;
    }
}

[Injectable(TypePriority = OnLoadOrder.PostLoad + 1)]
public sealed class HvkAttachmentConflicts(TemplateTable templates, ItemBaseClassService baseClasses) : IOnLoad
{
    public Task OnLoadAsync(CancellationToken cancellationToken)
    {
        var weapon = templates.Items[HvkIds.Weapon].Properties!;
        var kit = templates.Items[HvkIds.Kit].Properties!;
        var blocked = weapon.Slots!
            .Where(slot => slot.Name is "mod_barrel" or "mod_muzzle")
            .SelectMany(slot => slot.Properties?.Filters ?? [])
            .SelectMany(filter => filter.Filter ?? [])
            .ToHashSet();
        blocked.Add(BaseClasses.MUZZLE);
        blocked.Add(BaseClasses.BARREL);

        // The vanilla conflict check compares template IDs. Expand the categories after item mods load.
        kit.ConflictingItems = templates.Items.Values
            .Where(item => item.Type == "Item" && item.Id != HvkIds.Kit)
            .Where(item => blocked.Contains(item.Id) || baseClasses.ItemHasBaseClass(item.Id, blocked))
            .Select(item => item.Id)
            .Concat(kit.ConflictingItems ?? [])
            .ToHashSet();

        return Task.CompletedTask;
    }
}
