#if MISSION_CHEST_CONNECTED_TESTS
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using FunctionType = AORebirth.Enums.FunctionType;
using WeaponSlots = AORebirth.Enums.WeaponSlots;

static partial class ConnectedAcceptanceSmoke
{
    static GatewayTrial[] NamedGateways() =>
    [
        new(new("Technomaster Sinuh", CentralGateway,
            new Identity { Type = IdentityType.Terminal, Instance = unchecked((int)0xC002177D) },
            95351, new(347.269501f, 310.814819f, 407.764801f), FunctionType.TeleportProxy2,
            [51102, 6017, 0, 0, 100001, 71553, 500]),
            new(100.148865f, 11.665f, 110.949921f), new(349.852051f, 310.905f, 407.623810f),
            280556, new(100, 12, 110), new(358, 311, 411)),
        new(new("Ground Chief Vortexx", CentralGateway,
            new Identity { Type = IdentityType.Terminal, Instance = unchecked((int)0xC003177D) },
            95351, new(523.698608f, 310.849945f, 307.384155f), FunctionType.TeleportProxy2,
            [51102, 6061, 0, 0, 100001, 71597, 500]),
            new(161.744507f, 17.105f, 201.585205f), new(526.105896f, 310.912262f, 308.427277f),
            280557, new(190, 17, 210), new(518, 311, 315))
    ];

    static void ObserveNamedAppearance(ConnectedWireClient client, CollisionTrial trial, string phase, int instance)
    {
        string label = $"named-appearance-{trial.Destination}-{phase}";
        Require(ReadPortalSelf(client, trial.Actor).PlayfieldId == instance, label + "-playfield");
        bool IsNamed(SimpleCharFullUpdateMessage message) => message.Name == trial.Route.Id;
        bool vortexx = trial.Destination == 6061;
        var first = client.Received.OfType<SimpleCharFullUpdateMessage>().FirstOrDefault(IsNamed)
            ?? client.Wait<SimpleCharFullUpdateMessage>(IsNamed, PortalPacketDeadline);
        bool IsHand(WeaponItemFullUpdateMessage message) => message.Owner == first.Identity;
        if (vortexx && !client.Received.OfType<WeaponItemFullUpdateMessage>().Any(IsHand))
        {
            client.Wait<WeaponItemFullUpdateMessage>(IsHand, PortalPacketDeadline);
        }
        // Drain the remaining initial visibility burst to catch duplicate actors and unexpected hands.
        _ = client.ObserveFor(TimeSpan.FromMilliseconds(750)).Count();
        var updates = client.Received.OfType<SimpleCharFullUpdateMessage>().Where(IsNamed).ToArray();
        Require(updates.Select(m => m.Identity).Distinct().Count() == 1, label + "-unique-actor");
        (string Material, int Texture)[] materials = vortexx
            ? [("arms", 278689), ("feet", 278599), ("hands", 278596), ("legs", 278692), ("body", 278690)]
            : [("bug", 276977)];
        (byte Position, uint Id, int Override, byte Layer)[] meshes = vortexx
            ? [(0, 278822, 0, 2), (0, 40694, 0, 4), (1, 244919, 0, 2), (5, 278825, 0, 0)]
            : [];
        foreach (var npc in updates)
        {
            Console.WriteLine($"NAMED_APPEARANCE_PHASE={phase} PF={npc.PlayfieldId} INSTANCE={npc.Identity.Instance} NAME={npc.Name} LEVEL={npc.Level} MD={npc.MonsterData} SCALE={npc.MonsterScale} APPEARANCE={npc.Appearance.Value} FLAGS={(int)npc.CharacterFlags} EXPANSIONS={npc.Expansions}");
            Require(npc.TailFullyDecoded && npc.PlayfieldId == instance && npc.Level == 300
                && npc.MonsterData == (vortexx ? 269712u : 251781u)
                && npc.CharacterInfo is SimpleNpcInfo info && info.Family == (vortexx ? 135 : 220), label + "-identity");
            Require((int)npc.CharacterFlags == 268964353 && npc.AccountFlags == 0 && npc.Expansions == 0
                && npc.VisualFlags == 31 && npc.VisibleTitle == 0 && npc.OwnerInstance == null, label + "-flags");
            Require(npc.MonsterScale == (vortexx ? 219 : 137) && npc.Appearance.Value == (vortexx ? 1579u : 1227u)
                && npc.HeadMesh == (vortexx ? 40694u : (uint?)null), label + "-appearance");
            var overrides = npc.TextureOverrides.Select(t => (Material: t.Material.TrimEnd('\0'), t.Texture, t.Unknown1, t.Unknown2)).ToArray();
            var textures = npc.Textures.Select(t => (t.Place, t.Id, t.Unknown)).ToArray();
            var layers = npc.Meshes.Select(m => (m.Position, m.Id, m.OverrideTextureId, m.Layer)).ToArray();
            Console.WriteLine($"NAMED_APPEARANCE_MATERIALS={string.Join("|", overrides)} TEXTURES={string.Join("|", textures)} MESHES={string.Join("|", layers)}");
            Require(overrides.SequenceEqual(materials.Select(t => (t.Material, t.Texture, 0, 1))), label + "-materials");
            Require(textures.SequenceEqual(Enumerable.Range(0, 5).Select(slot => (slot, 0, 0))), label + "-textures");
            Require(layers.SequenceEqual(meshes), label + "-meshes");
        }
        var hands = client.Received.OfType<WeaponItemFullUpdateMessage>().Where(IsHand).ToArray();
        Require(hands.Length == (vortexx ? 1 : 0), label + "-visible-hand-count");
        foreach (var hand in hands)
        {
            Console.WriteLine($"NAMED_APPEARANCE_HAND={hand.Identity.Instance} OWNER={hand.Owner.Instance} SLOT={hand.Unknown2} STATS={string.Join(",", hand.Stats.Select(s => $"{(int)s.Value1}={s.Value2}"))}");
            Require(client.Received.IndexOf(hand) > client.Received.IndexOf(first), label + "-hand-after-owner");
            Require(hand.Identity.Type == IdentityType.WeaponInstance && hand.PlayfieldId == instance
                && hand.Unknown2 == (0x0100 | (int)WeaponSlots.Righthand), label + "-right-hand");
            Require(WeaponValue(hand, CharacterStat.ACGItemTemplateID) == 244802
                && WeaponValue(hand, CharacterStat.ACGItemTemplateID2) == 244802
                && WeaponValue(hand, CharacterStat.ACGItemLevel) == 300 && WeaponValue(hand, CharacterStat.Energy) == 30
                && WeaponValue(hand, CharacterStat.AttackDelay) == 235 && WeaponValue(hand, CharacterStat.RechargeDelay) == 235
                && hand.Stats.All(s => s.Value1 != CharacterStat.DamageType), label + "-visible-weapon");
        }
    }
}
#endif
