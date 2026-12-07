using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Spt.Mod;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Services.Modding.Custom;

namespace Hawks.Ash12Hvk;

[Injectable(TypePriority = OnLoadOrder.TraderRegistration - 1)]
public sealed class Ash12Parts(CustomItemService customItems, TemplateTable templates) : IOnLoad
{
    private const string NativeMagazine = "5caf1109ae9215753c44119f";
    private const string ExtendedMagazine = "0ac81f194567a6d0673a7241";
    private const string ExtendedCartridges = "0ac81f194567a6d0673a7242";

    public Task OnLoadAsync(CancellationToken cancellationToken)
    {
        var weapon = templates.Items[HvkIds.Weapon].Properties!;
        var donor = templates.Items[NativeMagazine];
        var entry = templates.Handbook.Items.Single(entry => entry.Id == NativeMagazine);
        var price = entry.Price ?? throw new InvalidDataException("The native ASh-12 magazine is missing its handbook price.");
        var result = customItems.CreateItemFromClone(new NewItemFromCloneDetails
        {
            ItemTplToClone = NativeMagazine,
            NewId = ExtendedMagazine,
            NewItemName = "hawks_ash12_magazine_30",
            ParentId = donor.Parent,
            HandbookParentId = entry.ParentId,
            HandbookPriceRoubles = price,
            FleaPriceRoubles = price,
            AddToHandbook = true,
            AddToFleaPriceDb = true,
            AddToWeaponShelf = false,
            Locales = new()
            {
                ["en"] = new() { Name = "ASh-12 12.7x55 30-round magazine", ShortName = "ASh-12 30", Description = "A 30-round extended magazine for the ASh-12." },
                ["ch"] = new() { Name = "ASh-12 12.7×55 30 发扩容弹匣", ShortName = "ASh-12 30", Description = "ASh-12 专用的 30 发扩容弹匣。" },
                ["jp"] = new() { Name = "ASh-12 12.7x55 30連マガジン", ShortName = "ASh-12 30", Description = "ASh-12用の30連拡張マガジン。" },
            },
        });
        if (!result.Success)
            throw new InvalidDataException(string.Join(", ", result.Errors));

        var magazine = templates.Items[ExtendedMagazine].Properties!;
        magazine.Prefab = magazine.Prefab! with { Path = "hawks_ash12_magazine_30.bundle" };
        magazine.CanSellOnRagfair = true;
        magazine.LoadUnloadModifier = 12;
        magazine.Ergonomics = (magazine.Ergonomics ?? 0) - 3;
        magazine.Cartridges = [magazine.Cartridges!.Single() with
        {
            Id = ExtendedCartridges,
            Parent = ExtendedMagazine,
            MaxCount = 30,
        }];
        foreach (var filter in weapon.Slots!.Single(slot => slot.Name == "mod_magazine").Properties!.Filters!)
        {
            if (filter.Filter!.Contains(NativeMagazine))
                filter.Filter.Add(ExtendedMagazine);
        }

        return Task.CompletedTask;
    }
}
