namespace ZoneEngine_New.Core.Mobs
{
    /// <summary>
    /// Behaviour switches a mob hash lists in <c>MonsterCombatRules.json</c> ("NEBG": { "Features": ["Guard"] }).
    /// </summary>
    public enum NpcFeature
    {
        /// <summary>Cannot be attacked and gets no combat brain (never aggroes or fights back).</summary>
        NoCombat,

        /// <summary>Stays at the authored spawn position and can still face and fight its targets.</summary>
        NoMove,

        Wander,

        /// <summary>
        /// Defends players: attacks any NPC within its aggro range (ProximityRangeOutdoors/Indoors) that is fighting a
        /// player or a player's pet. Otherwise an ordinary NPC (it can be attacked, and fights back). Which NPC families an
        /// NPC attacks on its own is MonsterCombatRules.json "Hates".
        /// </summary>
        Guard,

        /// <summary>
        /// Its corpse lasts 30 minutes instead of the usual 3 (<see cref="Entities.Corpse"/>). Set on its own for a
        /// template whose Flags has the boss bit (NpcTemplateCatalog), and can be listed for any other hash.
        /// </summary>
        Boss,

        /// <summary>
        /// Answers its kind's calls for help (Gameplay.json socialAggro) even when it has no aggressiveness of its own
        /// (BreedHostility 0). Without it, only aggressive NPCs and guards join a fight they were not part of.
        /// </summary>
        Social,

        /// <summary>Attacking this world encounter flags a player through the existing PvP rules.</summary>
        FlagAttackers,

        /// <summary>Use explicit attack and defense skills on zero-damage weapons that cast a nano on hit.</summary>
        UseOnHitWeaponRatings,

        /// <summary>Participates in the normal invasion kill and alien XP rules despite its specialized family.</summary>
        Invader,

        /// <summary>Repeatable objective actors that must not award ambient kill XP.</summary>
        NoKillExperience,
    }
}
