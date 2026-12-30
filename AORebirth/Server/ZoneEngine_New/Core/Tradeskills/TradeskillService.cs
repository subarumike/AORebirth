namespace ZoneEngine_New.Core.Tradeskills
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Linq;
    using System.Runtime.CompilerServices;

    using AORebirth.Enums;

    using SmokeLounge.AOtomation.Messaging.GameData;
    using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;

    using ZoneEngine_New.Core.Entities;
    using ZoneEngine_New.Core.Helpers;
    using ZoneEngine_New.Core.Inventory;
    using ZoneEngine_New.Core.Logging;

    /// <summary>
    /// Combines two inventory items by a <see cref="TradeskillCatalog"/> recipe, from the tradeskill window or from an
    /// item dragged onto another.
    /// Window (CellAO's handler, which ran against the live client): the client sends CharacterAction
    /// TradeskillSourceChanged / TradeskillTargetChanged with Parameter1 = container type, Parameter2 = slot
    /// (container 0 clears), and TradeskillBuildPressed with the chosen QL in Target.Instance. The server answers a
    /// changed slot with TradeskillSource / TradeskillTarget (Parameter2 = recipe count), and once both are set with
    /// TradeskillResult (Parameter1 = min QL, Parameter2 = result low id, Target = max QL : result high id),
    /// TradeskillNotValid, TradeskillOutOfRange (Parameter2 = lowest source QL) or TradeskillRequirement
    /// (Parameter1 = skill, Parameter2 = needed).
    /// Result (captures 2026-07-21/26, Arete combines): inputs deleted, FormatFeedback "You combined ...", then the
    /// result as an Overflow TemplateAction and ContainerAddItem; the client moves it to its first free slot, which is
    /// where it is persisted.
    /// Feedback is category 110 text the client formats (retail 2026-10-24): CombinedResult on success; CombineNeedsSkill
    /// then CombineFailed when skill is short; NoCombination for a drop no recipe takes.
    /// </summary>
    public sealed class TradeskillService
    {
        public enum CombineOutcome
        {
            /// <summary>No recipe for the two items; another use-item-on-item handler may take them.</summary>
            NoRecipe,

            /// <summary>A recipe matched but the combine was refused (feedback sent).</summary>
            Refused,

            Combined
        }

        const int OverflowNextFreeSlot = 0x6f;

        /// <summary>UseItemOnItemNoCombination's Target and Parameter1 as live sends them (meaning unknown).</summary>
        static readonly Identity NoCombinationTarget = new() { Type = (IdentityType)2, Instance = 0 };
        const int NoCombinationParameter1 = 2;

        readonly TradeskillCatalog? _fixedCatalog;
        readonly GameData.ContentSlot<GameData.TradeskillContent>? _content;
        readonly InventoryActionService _inventory;
        readonly IItemBuilder _items;
        readonly IItemTemplateCatalog _templates;
        readonly IZoneLogger _logger;
        readonly ConditionalWeakTable<Player, Window> _windows = new();

        sealed class Window
        {
            public Identity SourceSlot = Identity.None;
            public Identity TargetSlot = Identity.None;
            public Plan? Preview;
        }

        /// <summary>What a recipe makes from these two items for this player, before anything changes.</summary>
        sealed class Plan
        {
            public TradeskillRecipe Recipe = null!;
            public bool Swapped;
            public Item RecipeSource = null!;
            public Item RecipeTarget = null!;
            public int SourceCount;
            public int TargetCount;
            public int MinQl;
            public int MaxQl;
            public int PreviewLowId;
            public int PreviewHighId;
            public int OutOfRangeMinQl;
            /// <summary>The result range falls below the first declared result QL tier.</summary>
            public bool ResultQlNotCovered;
            /// <summary>The target is below the recipe's MinTargetQl.</summary>
            public bool TargetBelowMinQl;
            public bool OutsideIngredientBand;
            /// <summary>Even with every bump the result stays below the recipe's MinResultQl.</summary>
            public bool ResultBelowMinQl;
            public string? Refusal;
            public bool SkillRefusal;
            public List<(int Stat, int Needed)> MissingSkills = new();
        }

        public TradeskillService(TradeskillCatalog catalog, InventoryActionService inventory, IItemBuilder items,
            IItemTemplateCatalog templates, IZoneLogger logger)
            : this(inventory, items, templates, logger)
        {
            _fixedCatalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        }

        internal TradeskillService(GameData.ContentSlot<GameData.TradeskillContent> content, InventoryActionService inventory,
            IItemBuilder items, IItemTemplateCatalog templates, IZoneLogger logger)
            : this(inventory, items, templates, logger)
        {
            _content = content ?? throw new ArgumentNullException(nameof(content));
            LogSnapshot(_content.Current);
        }

        TradeskillService(InventoryActionService inventory, IItemBuilder items, IItemTemplateCatalog templates, IZoneLogger logger)
        {
            _inventory = inventory ?? throw new ArgumentNullException(nameof(inventory));
            _items = items ?? throw new ArgumentNullException(nameof(items));
            _templates = templates ?? throw new ArgumentNullException(nameof(templates));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        }

        public TradeskillCatalog Catalog => _content?.Current.Value.Catalog ?? _fixedCatalog!;

        void LogSnapshot(GameData.ContentSnapshot<GameData.TradeskillContent> snapshot)
        {
            var input = snapshot.Files.Single();
            _logger.Info($"Tradeskills: {input.RelativePath}: {snapshot.Value.Catalog.Count} recipes from {input.Source}; SHA256={input.Sha256} snapshot={snapshot.Identity}.");
        }

        /// <summary>
        /// Reads Tradeskills.json again (through the GameData override folder) and swaps the recipes in whole; a file
        /// that fails to read or parse keeps the old recipes. Reads a file: never call it on a playfield tick.
        /// </summary>
        public AORebirth.Modules.Content.GameDataReloadResult ReloadCatalog()
        {
            if (_content == null)
                return new(TradeskillCatalog.ReloadName, false, Catalog.Count, ["No reloadable GameData content provider."]);

            try
            {
                var loaded = _content.Reload();
                LogSnapshot(loaded);
                return new(TradeskillCatalog.ReloadName, true, loaded.Value.Catalog.Count, []);
            }
            catch (System.IO.InvalidDataException exception)
            {
                _logger.Warn("Tradeskills.json not reloaded; recipes unchanged: " + exception.Message);
                return new(TradeskillCatalog.ReloadName, false, Catalog.Count, [exception.Message]);
            }
        }

        // ------------------------------------------------------------------ window

        public void SourceChanged(Player player, int container, int slot) => SlotChanged(player, container, slot, isSource: true);

        public void TargetChanged(Player player, int container, int slot) => SlotChanged(player, container, slot, isSource: false);

        void SlotChanged(Player player, int container, int slot, bool isSource)
        {
            lock (player.PersistenceGate)
                SelectSlot(player, container, slot, isSource);
        }

        void SelectSlot(Player player, int container, int slot, bool isSource)
        {
            Window window = _windows.GetOrCreateValue(player);
            window.Preview = null;
            var picked = new Identity { Type = IdentityType.Inventory, Instance = slot };
            Item? item = container == (int)IdentityType.Inventory ? InventoryItem(player, picked) : null;
            if (isSource) window.SourceSlot = item == null ? Identity.None : picked;
            else window.TargetSlot = item == null ? Identity.None : picked;
            if (item == null)
                return;

            TradeskillCatalog catalog = Catalog;
            bool usable = isSource ? catalog.CanBeSource(item.LowId, item.HighId) : catalog.CanBeTarget(item.LowId, item.HighId);
            Send(player, isSource ? CharacterActionType.TradeskillSource : CharacterActionType.TradeskillTarget, new Identity(), 0, usable ? 1 : 0);
            Preview(player, window);
        }

        void Preview(Player player, Window window)
        {
            Item? source = InventoryItem(player, window.SourceSlot);
            Item? target = InventoryItem(player, window.TargetSlot);
            if (source == null || target == null)
                return;

            Plan? plan = ReferenceEquals(source, target) || source.Locked || target.Locked
                ? null : MakePlan(player, source, target);
            if (plan == null)
            {
                Send(player, CharacterActionType.TradeskillNotValid, new Identity(), 0, 0);
                return;
            }
            if (plan.OutOfRangeMinQl > 0)
            {
                Send(player, CharacterActionType.TradeskillOutOfRange, new Identity(), 0, plan.OutOfRangeMinQl);
                return;
            }
            if ((plan.Refusal != null && !plan.SkillRefusal)
                || (plan.ResultBelowMinQl && plan.MissingSkills.Count == 0))
            {
                Send(player, CharacterActionType.TradeskillNotValid, new Identity(), 0, 0);
                return;
            }

            foreach ((int stat, int needed) in plan.MissingSkills)
                Send(player, CharacterActionType.TradeskillRequirement, new Identity(), stat, needed);
            window.Preview = plan;
            Send(player, CharacterActionType.TradeskillResult,
                new Identity { Type = (IdentityType)plan.MaxQl, Instance = plan.PreviewHighId }, plan.MinQl, plan.PreviewLowId);
        }

        public void BuildPressed(Player player, int quality)
        {
            lock (player.PersistenceGate)
                BuildSelection(player, quality);
        }

        void BuildSelection(Player player, int quality)
        {
            if (!_windows.TryGetValue(player, out Window? window) || window.Preview is not { } preview)
            {
                ClientFeedback.Send(player, ClientFeedback.CombineNotPossible);
                return;
            }

            window.Preview = null;
            Combine(player, window.SourceSlot, window.TargetSlot, quality > 0 ? quality : null, preview);
        }

        // ------------------------------------------------------------------ drag

        /// <summary>
        /// An item used on another (GenericCmd UseItemOnItem), each in the main inventory or a carried bag (packed
        /// Backpack handle/slot). Never an item on itself.
        /// </summary>
        public CombineOutcome TryCombineDrag(Player player, Identity source, Identity target)
        {
            lock (player.PersistenceGate)
                return CombineDrag(player, source, target);
        }

        CombineOutcome CombineDrag(Player player, Identity source, Identity target)
        {
            if (!IsCombineSlot(source) || !IsCombineSlot(target) || source == target)
                return CombineOutcome.NoRecipe;
            Item? sourceItem = InventoryItem(player, source);
            Item? targetItem = InventoryItem(player, target);
            if (ReferenceEquals(sourceItem, targetItem))
                return CombineOutcome.NoRecipe;
            if (sourceItem == null || targetItem == null)
                return CombineOutcome.NoRecipe;
            if (!Catalog.TryMatch(sourceItem.LowId, sourceItem.HighId, targetItem.LowId, targetItem.HighId, out _, out _))
            {
                // Module API 1.6: an item used on another item is ItemUseOn; with no recipe it is refused.
                Modules.ModuleHooks.ActionAttempted(player, AORebirth.Modules.Events.PlayerActionKind.ItemUseOn, sourceItem.LowId,
                    AORebirth.Modules.Events.PlayerActionOutcome.Refused, AORebirth.Modules.Events.ActionRefusal.Other, sourceItem,
                    detail: "no combination");
                return CombineOutcome.NoRecipe;
            }

            CombineOutcome outcome = Combine(player, source, target, requestedQl: null);
            // A combine runs at once: refused (feedback sent), or started and done.
            if (outcome == CombineOutcome.Combined)
            {
                Modules.ModuleHooks.ActionAttempted(player, AORebirth.Modules.Events.PlayerActionKind.ItemUseOn, sourceItem.LowId,
                    AORebirth.Modules.Events.PlayerActionOutcome.Started, item: sourceItem);
                Modules.ModuleHooks.ActionResolved(player, AORebirth.Modules.Events.PlayerActionKind.ItemUseOn, sourceItem.LowId,
                    AORebirth.Modules.Events.PlayerActionOutcome.Executed, item: sourceItem);
            }
            else
                Modules.ModuleHooks.ActionAttempted(player, AORebirth.Modules.Events.PlayerActionKind.ItemUseOn, sourceItem.LowId,
                    AORebirth.Modules.Events.PlayerActionOutcome.Refused, AORebirth.Modules.Events.ActionRefusal.Requirements,
                    sourceItem, detail: "combine refused");
            return outcome;
        }

        /// <summary>
        /// An inventory item dropped on another (CharacterAction UseItemOnItem) that no recipe takes. Live answers
        /// UseItemOnItemNoCombination, then Feedback "No combination found!" (retail 2026-10-24T17:01:44Z).
        /// </summary>
        public static void NoCombination(Player player)
        {
            Send(player, CharacterActionType.UseItemOnItemNoCombination, NoCombinationTarget, NoCombinationParameter1, 0);
            ClientFeedback.Send(player, ClientFeedback.NoCombinationFound);
        }

        // ------------------------------------------------------------------ combine

        CombineOutcome Combine(Player player, Identity sourceSlot, Identity targetSlot, int? requestedQl, Plan? preview = null)
        {
            if (player.IsDead || player.IsPersistenceQuarantined || !player.Inventory.IsHydrated || sourceSlot == targetSlot)
                return CombineOutcome.Refused;

            Item? source = InventoryItem(player, sourceSlot);
            Item? target = InventoryItem(player, targetSlot);
            if (source == null || target == null || ReferenceEquals(source, target) || source.Locked || target.Locked)
            {
                ClientFeedback.Send(player, ClientFeedback.CombineNotPossible);
                return CombineOutcome.Refused;
            }

            Plan? plan = MakePlan(player, source, target);
            if (plan == null)
            {
                ClientFeedback.Send(player, ClientFeedback.CombineNotPossible);
                return CombineOutcome.NoRecipe;
            }
            if (preview != null && (plan.Recipe != preview.Recipe || plan.RecipeSource != preview.RecipeSource
                || plan.RecipeTarget != preview.RecipeTarget || plan.SourceCount != preview.SourceCount
                || plan.TargetCount != preview.TargetCount || plan.MinQl != preview.MinQl || plan.MaxQl != preview.MaxQl
                || plan.PreviewLowId != preview.PreviewLowId || plan.PreviewHighId != preview.PreviewHighId))
            {
                ClientFeedback.Send(player, ClientFeedback.CombineNotPossible);
                return CombineOutcome.Refused;
            }
            if (plan.SkillRefusal)
            {
                // Live: one FormatFeedback naming the skill short, then "Combine failed!" (retail 2026-10-24).
                foreach ((int stat, int needed) in plan.MissingSkills)
                    ClientFeedback.SendFormatted(player, ClientFeedback.CombineNeedsSkill,
                        NameOf(plan.RecipeSource), NameOf(plan.RecipeTarget), needed, SkillName(stat));
                ClientFeedback.Send(player, ClientFeedback.CombineFailed);
                return CombineOutcome.Refused;
            }
            // The client's own texts for a QL that is too low (a raw string here showed as an empty chat line).
            if (plan.TargetBelowMinQl)
            {
                ClientFeedback.SendFormatted(player, ClientFeedback.CombineItemQlTooLow, NameOf(plan.RecipeTarget), plan.Recipe.MinTargetQl);
                return CombineOutcome.Refused;
            }
            if (plan.OutOfRangeMinQl > 0)
            {
                ClientFeedback.SendFormatted(player, ClientFeedback.CombineSourceQlTooLow, NameOf(plan.RecipeSource),
                    NameOf(plan.RecipeTarget), plan.RecipeTarget.Quality, NameOf(plan.RecipeSource), plan.OutOfRangeMinQl);
                return CombineOutcome.Refused;
            }
            if (plan.ResultBelowMinQl)
            {
                // AOU: "If you receive a message to state that the combine is not possible, you need to increase your
                // nano programming skill enough to ensure that the bump to QL 100 can happen."
                ClientFeedback.Send(player, ClientFeedback.CombineNotPossible);
                return CombineOutcome.Refused;
            }
            if (plan.Refusal != null)
            {
                Feedback(player, plan.Refusal);
                return CombineOutcome.Refused;
            }

            TradeskillRecipe recipe = plan.Recipe;
            int quality = requestedQl is int asked ? Math.Clamp(asked, plan.MinQl, plan.MaxQl) : plan.MaxQl;
            if (!TryResultIds(recipe, quality, out int low, out int high))
            {
                ClientFeedback.Send(player, ClientFeedback.CombineNotPossible);
                return CombineOutcome.Refused;
            }
            bool explicitQuantities = recipe.SourceQuantity.HasValue || recipe.TargetQuantity.HasValue || recipe.ResultQuantity.HasValue;
            Ingredient[] ingredients;
            Item[] results;
            int[] resultSlots;

            lock (player.PersistenceGate)
            {
                Identity recipeSourceSlot = SlotOf(plan.RecipeSource, sourceSlot, targetSlot, source);
                Identity recipeTargetSlot = SlotOf(plan.RecipeTarget, sourceSlot, targetSlot, source);
                if (!TryCaptureIngredient(player, recipeSourceSlot, plan.RecipeSource, recipe.SourceQuantity, recipe.ConsumeSource, out Ingredient first)
                    || !TryCaptureIngredient(player, recipeTargetSlot, plan.RecipeTarget, recipe.TargetQuantity, recipe.ConsumeTarget, out Ingredient second)
                    || first.Item.InstanceId == second.Item.InstanceId)
                {
                    ClientFeedback.Send(player, ClientFeedback.CombineNotPossible);
                    return CombineOutcome.Refused;
                }

                string? quantityRefusal = QuantityRefusal(first.Item, recipe.SourceQuantity, recipe.ConsumeSource)
                    ?? QuantityRefusal(second.Item, recipe.TargetQuantity, recipe.ConsumeTarget);
                if (quantityRefusal != null)
                {
                    Feedback(player, quantityRefusal);
                    return CombineOutcome.Refused;
                }

                int quantity = recipe.ResultQuantity ?? 1;
                if (IsUniqueResult(low, high) && (quantity > 1 || Trade.TradeRules.WouldDuplicateUnique(player, low, high)))
                {
                    Feedback(player, "You can only have one of the resulting item.");
                    return CombineOutcome.Refused;
                }

                bool stackResult = false;
                if (recipe.ResultQuantity.HasValue)
                {
                    Item prototype = _items.Create(low, high, quality, ItemSource.Other);
                    stackResult = IsCraftingStack(prototype);
                }
                int instanceCount = stackResult ? 1 : quantity;
                Container page = player.Inventory.Inventory;
                ingredients = [first, second];
                Ingredient[] consumed = ingredients.Where(ingredient => ingredient.ConsumedCount > 0).ToArray();
                var freed = consumed.Where(ingredient => ingredient.Retired && ReferenceEquals(ingredient.Page, page))
                    .Select(ingredient => ingredient.Placement).ToHashSet();

                // A partial stack or a consumed bag slot leaves no room for a result in the main inventory.
                resultSlots = Enumerable.Range(page.Offset, page.Capacity)
                    .Where(slot => (!page.Content.ContainsKey(slot) || freed.Contains(slot))
                        && (!explicitQuantities || !page.IsReserved(slot)))
                    .Take(instanceCount)
                    .ToArray();
                if (resultSlots.Length != instanceCount)
                {
                    Feedback(player, "Your inventory is full. Free a slot and try the combine again.");
                    return CombineOutcome.Refused;
                }

                results = new Item[instanceCount];
                var changes = new List<InventoryRowChange>(consumed.Length + instanceCount);
                var graveyard = new Identity { Type = IdentityType.None, Instance = player.Identity.Instance };
                foreach (Ingredient ingredient in consumed)
                {
                    InventoryRowChange change = ingredient.Retired
                        ? new(ingredient.Item, graveyard, ingredient.Item.InstanceId, ingredient.OriginalCount, Retired: true)
                        : new(ingredient.Item, ingredient.Page.Identity, ingredient.Placement, ingredient.Remaining);
                    changes.Add(change);
                }
                for (int index = 0; index < results.Length; index++)
                {
                    Item item = _items.CreateWithNewInstance(low, high, quality, ItemSource.Other);
                    if (stackResult)
                        item.StackCount = quantity;
                    results[index] = item;
                    changes.Add(new(item, page.Identity, resultSlots[index], item.StackCount));
                }

                // Carried items are owned by this character's persistence gate. Their hydrated item type can
                // differ from the stored type, so use the regular inventory mutation and count CAS.
                bool committed = _inventory.TryCommit(player, changes,
                    () => !player.IsDead
                        && ingredients.All(ingredient => IsCurrentIngredient(player, ingredient))
                        && resultSlots.All(slot => !page.Content.ContainsKey(slot) || freed.Contains(slot)),
                    () => PublishCraft(player, source, target, consumed, page, resultSlots, results, explicitQuantities));
                if (!committed)
                {
                    Feedback(player, "The combine could not be completed.");
                    return CombineOutcome.Refused;
                }
            }

            foreach (Ingredient used in ingredients)
            {
                if (used.ConsumedCount > 0)
                    Modules.ModuleHooks.ItemMoved(player, used.Item, Modules.ModuleHooks.Place(AORebirth.Modules.Events.ItemPlaceKind.Inventory),
                        Modules.ModuleHooks.Place(AORebirth.Modules.Events.ItemPlaceKind.Destroyed), used.ConsumedUnits);
            }
            foreach (Item item in results)
            {
                Modules.ModuleHooks.ItemMoved(player, item, Modules.ModuleHooks.Place(AORebirth.Modules.Events.ItemPlaceKind.None),
                    Modules.ModuleHooks.Place(AORebirth.Modules.Events.ItemPlaceKind.Inventory));
                item.Definition.SendEventText(player, EventType.OnCreate);
            }

            Item result = results[0];
            int xp = Xp(player, result.Quality);
            if (xp > 0)
                player.AwardXp(xp, XpSource.Tradeskill);
            player.Playfield?.GetService<Quests.QuestService>()?.OnItemAssembled(player, result);
            player.Playfield?.GetService<Missions.AuthoredQuestService>()?.OnItemAssembled(player, result);
            if (_windows.TryGetValue(player, out Window? window))
            {
                if (recipe.ConsumeSource || recipe.ConsumeTarget)
                    window.SourceSlot = window.TargetSlot = Identity.None;
            }
            _logger.Info(string.Format(CultureInfo.InvariantCulture,
                "Tradeskill char={0} recipe={1} ({2}) {3}/{4} ql{5} + {6}/{7} ql{8} -> {9}/{10} ql{11} slot={12} xp={13}",
                player.Identity.Instance, recipe.Key, recipe.Origin, source.LowId, source.HighId, source.Quality,
                target.LowId, target.HighId, target.Quality, result.LowId, result.HighId, result.Quality, resultSlots[0], xp));
            return CombineOutcome.Combined;
        }

        static string? QuantityRefusal(Item item, int? quantity, bool consume)
        {
            int required = quantity ?? 1;
            if (item.StackCount < required)
                return "There are not enough items in the selected stack.";
            if (!quantity.HasValue && consume && item.StackCount > 1)
                return "Split the stack first: only one item can be used in a combine.";
            if (quantity.HasValue && required > 1 && !IsCraftingStack(item))
                return "This ingredient does not support stack quantities.";
            return null;
        }

        static bool IsCraftingStack(Item item) => InventoryStacking.IsStackable(item) && !item.Definition.IsClipWeapon;

        readonly record struct Ingredient(Identity Slot, Container Page, int Placement, Item Item, int OriginalCount,
            int ConsumedCount, int ConsumedUnits)
        {
            internal int Remaining => OriginalCount - ConsumedCount;
            internal bool Retired => Remaining == 0;
        }

        static bool TryCaptureIngredient(Player player, Identity slot, Item expected, int? quantity, bool consume,
            out Ingredient ingredient)
        {
            ingredient = default;
            if (!TryResolveCombineSlot(player, slot, out Container page, out int placement, out Item item)
                || !ReferenceEquals(item, expected) || item.Locked || item.InstanceId <= 0)
                return false;
            int units = consume ? quantity ?? 1 : 0;
            int deduction = consume && quantity.HasValue && !IsCraftingStack(item) ? item.StackCount : units;
            ingredient = new(slot, page, placement, item, item.StackCount, deduction, units);
            return true;
        }

        static bool IsCurrentIngredient(Player player, Ingredient ingredient)
            => TryResolveCombineSlot(player, ingredient.Slot, out Container page, out int placement, out Item item)
                && ReferenceEquals(page, ingredient.Page) && placement == ingredient.Placement
                && ReferenceEquals(item, ingredient.Item) && !item.Locked && item.StackCount == ingredient.OriginalCount;

        void PublishCraft(Player player, Item source, Item target, Ingredient[] consumed, Container page,
            int[] resultSlots, Item[] results, bool explicitQuantities)
        {
            foreach (Ingredient ingredient in consumed)
            {
                if (ingredient.Retired)
                {
                    if (!ingredient.Page.Content.Remove(ingredient.Placement))
                        throw new InvalidOperationException("Validated tradeskill ingredient slot changed.");
                    if (!explicitQuantities)
                    {
                        // The legacy client drops a bag item by the packed Backpack identity it used for that slot.
                        player.Session?.Send(new CharacterActionMessage
                        {
                            Identity = player.Identity, Action = CharacterActionType.DeleteItem, Target = ingredient.Slot
                        });
                    }
                }
                else ingredient.Item.StackCount = ingredient.Remaining;
            }
            for (int index = 0; index < results.Length; index++)
            {
                if (!page.Add(resultSlots[index], results[index]))
                    throw new InvalidOperationException("Reserved tradeskill result slot changed.");
            }

            Item result = results[0];
            ClientFeedback.SendFormatted(player, ClientFeedback.CombinedResult, NameOf(source), NameOf(target), result.Quality, NameOf(result));
            if (explicitQuantities)
            {
                player.Session?.Send(player.Inventory.BuildCarriedInventoryUpdate(player.Identity));
                foreach (Container bag in consumed.Select(ingredient => ingredient.Page).Where(p => !ReferenceEquals(p, page)).Distinct())
                    player.Session?.Send(bag.BuildInventoryUpdateMessage(player.Identity, bag.Identity, bag.InventoryHandle, unknown1: 3));
                return;
            }

            // Original Arete combines announce through overflow, which the client moves to its first free carried slot.
            player.Session?.Send(new TemplateActionMessage
            {
                Identity = player.Identity, ItemLowId = result.LowId, ItemHighId = result.HighId, Quality = result.Quality,
                Count = result.StackCount, Action = TemplateActionType.Overflow,
                Placement = new Identity { Type = IdentityType.OverflowWindow, Instance = 0 }
            });
            player.Session?.Send(new ContainerAddItemMessage
            {
                Identity = player.Identity,
                SourceContainer = new Identity { Type = IdentityType.OverflowWindow, Instance = 0 },
                Target = new Identity { Type = IdentityType.OverflowWindow, Instance = player.Identity.Instance },
                TargetPlacement = OverflowNextFreeSlot
            });
        }

        static Identity SlotOf(Item item, Identity sourceSlot, Identity targetSlot, Item sourceItem)
            => ReferenceEquals(item, sourceItem) ? sourceSlot : targetSlot;

        Plan? MakePlan(Player player, Item source, Item target)
        {
            Plan? firstRefusal = null;
            Plan? bandRefusal = null;
            foreach ((TradeskillRecipe recipe, bool swapped) in Catalog.Candidates(source.LowId, source.HighId, target.LowId, target.HighId))
            {
                Plan plan = MakeCandidate(player, source, target, recipe, swapped);
                if (plan.ResultQlNotCovered)
                    continue;
                if (plan.Refusal == null && !plan.ResultBelowMinQl)
                    return plan;
                // Prefer the refusal for the supplied QLs. Higher-priority rows can
                // describe other output bands of the same ingredient pair.
                if (!plan.OutsideIngredientBand)
                    bandRefusal ??= plan;
                firstRefusal ??= plan;
            }

            return bandRefusal ?? firstRefusal;
        }

        Plan MakeCandidate(Player player, Item source, Item target, TradeskillRecipe recipe, bool swapped)
        {
            var plan = new Plan
            {
                Recipe = recipe, Swapped = swapped,
                RecipeSource = swapped ? target : source,
                RecipeTarget = swapped ? source : target,
                SourceCount = (swapped ? target : source).StackCount,
                TargetCount = (swapped ? source : target).StackCount
            };
            int targetQl = plan.RecipeTarget.Quality;
            int sourceQl = plan.RecipeSource.Quality;

            if (recipe.MinTargetQl > 0 && targetQl < recipe.MinTargetQl)
            {
                plan.TargetBelowMinQl = true;
                plan.Refusal = string.Format(CultureInfo.InvariantCulture, "The target must be at least quality level {0}.", recipe.MinTargetQl);
            }

            if (sourceQl < recipe.MinSourceQl || (recipe.MaxSourceQl > 0 && sourceQl > recipe.MaxSourceQl)
                || (recipe.MaxTargetQl > 0 && targetQl > recipe.MaxTargetQl))
                plan.Refusal ??= "An ingredient is outside the recipe's quality range.";

            plan.OutsideIngredientBand = plan.Refusal != null;
            foreach (TradeskillRelativeQl rule in recipe.RelativeQl)
                CheckRelativeQl(plan, rule, sourceQl, targetQl);

            if (recipe.Priority.HasValue || recipe.SourceQuantity.HasValue || recipe.TargetQuantity.HasValue || recipe.ResultQuantity.HasValue)
                plan.Refusal ??= QuantityRefusal(plan.RecipeSource, recipe.SourceQuantity, recipe.ConsumeSource)
                    ?? QuantityRefusal(plan.RecipeTarget, recipe.TargetQuantity, recipe.ConsumeTarget);

            int? skillBumps = null;
            foreach (TradeskillSkill skill in recipe.Skills)
            {
                int needed = SkillNeeded(skill, skill.QlBasis == TradeskillInput.Source ? sourceQl : targetQl);
                int have = player.Stats.GetOrZero((CharacterStat)skill.Stat);
                if (have < needed)
                    plan.MissingSkills.Add((skill.Stat, needed));
                if (skill.PerBump > 0)
                {
                    int contribution = have <= needed ? 0 : (have - needed) / skill.PerBump;
                    skillBumps = skillBumps is int current
                        ? CombineSkillBumps(current, contribution, recipe.BumpAggregation!.Value)
                        : contribution;
                }
            }
            if (plan.MissingSkills.Count > 0 && plan.Refusal == null)
                plan.SkillRefusal = true;
            if (plan.MissingSkills.Count > 0)
                plan.Refusal ??= string.Format(CultureInfo.InvariantCulture, "You need {0} more skill to combine these.",
                    string.Join(", ", plan.MissingSkills.Select(m => m.Needed + " " + (CharacterStat)m.Stat)));
            int bumps = recipe.LimitBumps(skillBumps ?? 0, sourceQl, targetQl);

            (int resultMin, int resultMax) = ResultQlRange(recipe);
            if (recipe.QualityFormula is { } formula)
            {
                int min = Math.Max(resultMin, formula.MinQl);
                int max = formula.MaxQl == 0 ? resultMax : Math.Min(resultMax, formula.MaxQl);
                if (min > max)
                    plan.Refusal ??= "The result template is outside the recipe's quality range.";
                else
                {
                    int basis = formula.Basis == TradeskillInput.Source ? sourceQl : targetQl;
                    decimal value = Round(basis * formula.Percent / 100m + formula.Offset, formula.Rounding);
                    plan.MinQl = plan.MaxQl = (int)Math.Clamp(value, min, max);
                }
            }
            else switch (recipe.ResultQl)
            {
                case TradeskillResultQl.Fixed:
                    int fixedQl = recipe.FixedQl!.Value;
                    plan.MinQl = plan.MaxQl = recipe.ClampFixedQl == true ? Math.Clamp(fixedQl, resultMin, resultMax) : fixedQl;
                    break;
                case TradeskillResultQl.Source:
                    plan.MinQl = plan.MaxQl = Math.Clamp(sourceQl, resultMin, resultMax);
                    break;
                case TradeskillResultQl.Target:
                    plan.MinQl = Math.Clamp(targetQl, resultMin, resultMax);
                    plan.MaxQl = (int)Math.Clamp((long)targetQl + bumps, plan.MinQl, resultMax);
                    break;
                default:
                    throw new InvalidOperationException("The published recipe has an invalid result quality mode.");
            }
            if (recipe.MinResultQl > 0)
            {
                if (plan.MaxQl < recipe.MinResultQl)
                    plan.ResultBelowMinQl = true;
                else
                    plan.MinQl = Math.Max(plan.MinQl, recipe.MinResultQl);
            }

            if (!TryResultIds(recipe, plan.MinQl, out plan.PreviewLowId, out _)
                || !TryResultIds(recipe, plan.MaxQl, out _, out plan.PreviewHighId)
                || !ResultQlTierRangeIsValid(recipe, plan.MinQl, plan.MaxQl))
                plan.ResultQlNotCovered = true;

            return plan;
        }

        internal static int SkillNeeded(TradeskillSkill skill, int basisQl)
            => skill.Value > 0 ? skill.Value : (int)Math.Min(int.MaxValue, Round(skill.Percent * basisQl / 100m, skill.Rounding));

        internal static int CombineSkillBumps(int left, int right, TradeskillBumpAggregation aggregation) => aggregation switch
        {
            TradeskillBumpAggregation.Minimum => Math.Min(left, right),
            TradeskillBumpAggregation.Maximum => Math.Max(left, right),
            TradeskillBumpAggregation.Sum => (int)Math.Min((long)left + right, int.MaxValue),
            _ => throw new ArgumentOutOfRangeException(nameof(aggregation))
        };

        static decimal Round(decimal value, TradeskillRounding rounding) => rounding switch
        {
            TradeskillRounding.Ceiling => Math.Ceiling(value),
            TradeskillRounding.Floor => Math.Floor(value),
            TradeskillRounding.Nearest => Math.Round(value, MidpointRounding.AwayFromZero),
            _ => throw new ArgumentOutOfRangeException(nameof(rounding))
        };

        static void CheckRelativeQl(Plan plan, TradeskillRelativeQl rule, int sourceQl, int targetQl)
        {
            bool checksSource = rule.Input == TradeskillInput.Source;
            int basis = checksSource ? targetQl : sourceQl;
            int required = (int)Math.Min(int.MaxValue, Round(basis * rule.Percent / 100m, rule.Rounding));
            if ((checksSource ? sourceQl : targetQl) >= required)
                return;
            if (checksSource)
                plan.OutOfRangeMinQl = Math.Max(plan.OutOfRangeMinQl, required);
            string input = checksSource ? "source" : "target";
            plan.Refusal ??= FormattableString.Invariant($"The {input} must be at least quality level {required}.");
        }

        (int Low, int High) ResultIds(TradeskillRecipe recipe)
            => OrderResultIds(recipe.Result.LowId, recipe.Result.HighId > 0 ? recipe.Result.HighId : recipe.Result.LowId);

        bool TryResultIds(TradeskillRecipe recipe, int quality, out int low, out int high)
        {
            low = recipe.Result.LowId;
            high = recipe.Result.HighId > 0 ? recipe.Result.HighId : low;
            if (recipe.ResultQlTiers.Count > 0)
            {
                TradeskillResultQlTier? tier = recipe.ResultQlTiers.LastOrDefault(candidate => quality >= candidate.MinQl);
                if (tier == null)
                {
                    low = high = 0;
                    return false;
                }
                low = tier.LowId;
                high = tier.HighId;
            }

            (low, high) = OrderResultIds(low, high);
            if (recipe.ResultQlTiers.Count > 0)
            {
                if (!_templates.TryGet(low, out ItemTemplate lowTemplate) || !_templates.TryGet(high, out ItemTemplate highTemplate)
                    || lowTemplate.Quality <= 0 || highTemplate.Quality <= 0
                    || quality < Math.Min(lowTemplate.Quality, highTemplate.Quality)
                    || quality > Math.Max(lowTemplate.Quality, highTemplate.Quality))
                {
                    low = high = 0;
                    return false;
                }
            }
            return true;
        }

        bool ResultQlTierRangeIsValid(TradeskillRecipe recipe, int minQl, int maxQl)
        {
            if (recipe.ResultQlTiers.Count == 0)
                return true;

            int tierIndex = -1;
            for (int index = 0; index < recipe.ResultQlTiers.Count; index++)
            {
                if (recipe.ResultQlTiers[index].MinQl > minQl)
                    break;
                tierIndex = index;
            }
            if (tierIndex < 0)
                return false;

            int segmentMin = minQl;
            while (segmentMin <= maxQl)
            {
                TradeskillResultQlTier tier = recipe.ResultQlTiers[tierIndex];
                if (!_templates.TryGet(tier.LowId, out ItemTemplate lowTemplate)
                    || !_templates.TryGet(tier.HighId, out ItemTemplate highTemplate)
                    || lowTemplate.Quality <= 0 || highTemplate.Quality <= 0
                    || segmentMin < Math.Min(lowTemplate.Quality, highTemplate.Quality))
                    return false;

                int templateMax = Math.Max(lowTemplate.Quality, highTemplate.Quality);
                tierIndex++;
                if (tierIndex == recipe.ResultQlTiers.Count || recipe.ResultQlTiers[tierIndex].MinQl > maxQl)
                    return maxQl <= templateMax;

                // The next tier owns its inclusive minimum. Adjacent or overlapping
                // template ranges cover the transition; a gap leaves a selectable QL uncovered.
                segmentMin = recipe.ResultQlTiers[tierIndex].MinQl;
                if (segmentMin - templateMax > 1)
                    return false;
            }
            return false;
        }

        (int Low, int High) OrderResultIds(int low, int high)
        {
            // The lower-QL template first (items.dat pairs are not always ascending by id).
            if (_templates.TryGet(low, out ItemTemplate lowTemplate) && _templates.TryGet(high, out ItemTemplate highTemplate)
                && lowTemplate.Quality > highTemplate.Quality)
                (low, high) = (high, low);
            return (low, high);
        }

        /// <summary>The result template carries the Unique item flag (either end of its QL pair).</summary>
        bool IsUniqueResult(int low, int high)
            => (_templates.TryGet(low, out ItemTemplate l) && (l.Flags & (int)AORebirth.Enums.ItemFlags.Unique) != 0)
                || (_templates.TryGet(high, out ItemTemplate h) && (h.Flags & (int)AORebirth.Enums.ItemFlags.Unique) != 0);

        (int Min, int Max) ResultQlRange(TradeskillRecipe recipe)
        {
            if (recipe.ResultQlTiers.Count > 0)
            {
                int[] qualities = recipe.ResultQlTiers.SelectMany(tier => new[] { tier.LowId, tier.HighId })
                    .Select(id => _templates.TryGet(id, out ItemTemplate template) ? template.Quality : 0)
                    .Where(quality => quality > 0).ToArray();
                if (qualities.Length > 0)
                    return (qualities.Min(), qualities.Max());
            }

            (int low, int high) = ResultIds(recipe);
            int min = _templates.TryGet(low, out ItemTemplate l) && l.Quality > 0 ? l.Quality : 1;
            int max = _templates.TryGet(high, out ItemTemplate h) && h.Quality > 0 ? h.Quality : min;
            return (Math.Min(min, max), Math.Max(min, max));
        }

        /// <summary>
        /// XP for a combine: the result's QL x Gameplay.json xp.tradeskillXpPerQl, only while xp.tradeskillGrantsXp is on;
        /// 0 otherwise.
        /// </summary>
        static int Xp(Player player, int quality)
        {
            Configuration.GameplayXp? rules = player.Playfield?.GetService<Configuration.GameplaySettings>()?.Xp;
            if (rules is not { TradeskillGrantsXp: true, TradeskillXpPerQl: int rate } || quality <= 0)
                return 0;
            return (int)Math.Min(int.MaxValue, (long)quality * rate);
        }

        string NameOf(Item item)
        {
            if (!string.IsNullOrEmpty(item.Definition?.Name))
                return item.Definition!.Name;
            return _templates.TryGet(item.LowId, out ItemTemplate template) && !string.IsNullOrEmpty(template.Name) ? template.Name : "item";
        }

        /// <summary>The client's short skill name (Text.json category 2003, e.g. 159 "Pharma Tech").</summary>
        string SkillName(int stat)
            => (_content?.Current.Value.StatNames ?? GameData.ClientStatNames.Empty).TryGet(stat, out string? name)
                ? name! : ((CharacterStat)stat).ToString();

        static bool IsCombineSlot(Identity slot) => slot.Type is IdentityType.Inventory or IdentityType.Backpack;

        /// <summary>
        /// A combine ingredient's page, placement and item: a main-inventory slot, or a carried bag's packed Backpack slot
        /// (hydrated, removable, not locked). Bank, wear pages and overflow are never combined from.
        /// </summary>
        static bool TryResolveCombineSlot(Player player, Identity slot, out Container page, out int placement, out Item item)
        {
            if (slot.Type == IdentityType.Backpack)
                return player.Inventory.TryGetCarriedBackpackItem(slot, out page, out placement, out item);

            page = player.Inventory.Inventory;
            placement = slot.Instance;
            item = null!;
            return slot.Type == IdentityType.Inventory && placement >= 0 && page.Content.TryGetValue(placement, out item!);
        }

        static Item? InventoryItem(Player player, Identity slot)
            => TryResolveCombineSlot(player, slot, out _, out _, out Item item) ? item : null;

        static void Send(Player player, CharacterActionType action, Identity target, int parameter1, int parameter2)
            => player.Session?.Send(new CharacterActionMessage
            {
                Identity = player.Identity, Action = action, Target = target, Parameter1 = parameter1, Parameter2 = parameter2
            });

        /// <summary>
        /// A server-worded line as plain-text feedback (category 110 / <see cref="ClientFeedback.PlainText"/>). A bare
        /// FormatFeedback string is not a format the client reads: it showed an empty chat line.
        /// </summary>
        static void Feedback(Player player, string text)
            => ClientFeedback.SendFormatted(player, ClientFeedback.PlainText, text);
    }
}
