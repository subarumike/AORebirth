namespace AORebirth.Database.Schema;

public enum SchemaState { SCHEMA_CURRENT, SCHEMA_MIGRATION_REQUIRED, SCHEMA_INCOMPATIBLE, DATABASE_UNREACHABLE }

public sealed record SchemaCheckResult(SchemaState State, string Message, IReadOnlyList<string> PendingMigrations)
{
    public bool IsCurrent => State == SchemaState.SCHEMA_CURRENT;
}

public sealed record ColumnRequirement(string Table, string Column, string DataType, bool? Unsigned = null);
public sealed record SchemaColumn(string Table, string Column, string DataType, string ColumnType);
public sealed record SchemaIndex(string Table, string Name, bool Unique, string Columns);
public sealed record SchemaSnapshot(
    IReadOnlyList<SchemaColumn> Columns,
    IReadOnlyList<SchemaIndex> Indexes,
    IReadOnlyList<string> AppliedMigrations,
    long? NextInstanceId,
    long MaximumInstanceId,
    IReadOnlyDictionary<string, string> TableEngines);

/// <summary>Versioned minimum contract actually consumed by the NewEngine repositories.</summary>
public static class SchemaContract
{
    public static readonly IReadOnlyList<string> MigrationNames = Array.AsReadOnly(new[]
    {
        "20260904_item_instances_from_legacy.sql",
        "20260905_item_instance_id_sequence.sql",
        "20260906_item_instances_source.sql",
        "20260908_generated_mission_state.sql",
        "20260925_character_skill_locks.sql",
        "20260927_character_quests.sql",
        "20260928_quest_dungeon_keys.sql",
        "20261001_character_perk_locks.sql",
        "20261013_character_research.sql",
        "20261016_character_nano_line_locks.sql",
        "20261025_character_pet_names.sql",
        "20261029_daily_login_claims.sql",
        "20261030_daily_login_character_scope.sql",
        "20261102_account_sanctions.sql",
        "20261107_org_lockout.sql",
        "20261109_org_anar_pend_kick.sql",
        "20261111_character_played_born.sql",
        "20261112_org_member_tax.sql",
        "20261112_org_vote.sql",
        "20261116_pork_meta.sql",
        "20261121_organizations_name_unique.sql",
        "20261207_world_spawn_lifecycle.sql",
        "20261208_world_spawn_corpses.sql",
        "20261208_world_spawn_kill_xp.sql",
        "20261226_item_expiry.sql"
    });

    // Other governed components may legitimately record these unrelated migrations.
    public static readonly IReadOnlyList<string> OtherKnownMigrations = Array.AsReadOnly(new[]
    {
        "20260816_account_email_verification_tokens.sql",
        "20260831_account_password_reset_tokens.sql"
    });

    public static readonly IReadOnlyList<ColumnRequirement> Columns = BuildColumns();

    // Mike explicitly approved the additive generated-mission schema on 2026-09-08.
    // Existing authored mission/reward tables remain baseline-owned, never bootstrapped here.
    public static readonly IReadOnlyList<string> MigrationOwnedTables = Array.AsReadOnly(new[]
    {
        "item_instances", "item_instance_id_sequence", "schema_migrations",
        "generatedmissionsequences", "generatedmissionbatches", "generatedmissionoffers",
        "generatedmissionbindings", "generatedmissionobservations", "generatedmissionartifacts", "generatedmissionobjects",
        "characterskilllocks", "characterquests", "generatedquests", "questdungeonkeys",
        "characterperklocks", "characterresearch", "characternanolinelocks", "characterpetnames", "dailyloginclaims",
        "account_sanctions", "org_lockout", "org_anar_pend_kick", "characterplayedborn", "org_member_tax",
                "org_vote", "org_vote_choice", "org_vote_member",
        "character_bio_meta", "org_stats_meta", "org_online_meta", "world_spawn_lifecycle", "world_spawn_corpses",
        "character_world_kill_xp"
    });

    public static readonly IReadOnlyList<(string Table, string Columns)> UniqueKeys = Array.AsReadOnly(new[]
    {
        ("item_instances", "InstanceId"), ("item_instances", "ContainerType,ContainerInstance,ContainerPlacement"),
        ("item_instance_id_sequence", "Id"), ("schema_migrations", "MigrationName"), ("stats", "Type,Instance,StatId"),
        ("missionrewardledger", "CharacterId,QuestId,RewardKey"), ("charactersactivenanos", "Id"), ("generatedmissionsequences", "SequenceName"),
        ("missionstates", "CharacterId,QuestId"), ("missionobjectiveprogress", "CharacterId,QuestId,ObjectiveId"),
        ("missionflags", "CharacterId,QuestId,FlagKey"), ("missionaccountflags", "AccountKey,FlagKey"),
        ("missionobjectiveobservations", "CharacterId,QuestId,ObjectiveId,ObservationKey"),
        ("generatedmissionbatches", "OwnerId,BatchIdentity"), ("generatedmissionbatches", "BatchIdentity"),
        ("generatedmissionoffers", "OfferType,OfferInstance"), ("generatedmissionoffers", "OwnerId,BatchIdentity,OfferIndex"),
        ("generatedmissionbindings", "QuestType,QuestInstance"), ("generatedmissionbindings", "OwnerId,OfferType,OfferInstance"),
        ("generatedmissionbindings", "ActivePlayfield"), ("generatedmissionbindings", "KeyInstance"),
        ("generatedmissionobservations", "OwnerId,QuestType,QuestInstance,ObservationIdentity"),
        ("generatedmissionartifacts", "InstanceId"), ("generatedmissionobjects", "QuestType,QuestInstance,RuntimeType,RuntimeInstance"),
        ("generatedmissionobjects", "RuntimeType,RuntimeInstance"), ("characterskilllocks", "CharacterId,StatId"),
        ("characterquests", "CharacterId,QuestId"), ("generatedquests", "QuestId"), ("questdungeonkeys", "KeyInstanceId"),
        ("characterperklocks", "CharacterId,PerkId"),
        ("characterresearch", "CharacterId,ResearchId"),
        ("characternanolinelocks", "CharacterId,NanoStrain"),
        ("characterpetnames", "CharacterId,PetType"),
        ("dailyloginclaims", "Id"), ("dailyloginclaims", "ClaimToken"), ("dailyloginclaims", "CharacterId,ClaimDateUtc"),
        ("account_sanctions", "SanctionId"), ("org_lockout", "char_id"),
        ("org_anar_pend_kick", "org_id,kicked_id,kicker_id"),
        ("characterplayedborn", "char_id"),
        ("org_member_tax", "char_id"),
        ("org_vote", "vote_id"), ("org_vote_choice", "vote_id,choice_no"), ("org_vote_member", "vote_id,char_id"),
        ("character_bio_meta", "id_char"), ("org_stats_meta", "id_org"), ("org_online_meta", "id_org"),
        ("organizations", "Name"),
        ("world_spawn_lifecycle", "Playfield,Instance,Placement"),
        ("world_spawn_corpses", "CorpseId"), ("world_spawn_corpses", "OperationId"),
        ("character_world_kill_xp", "QueueId"), ("character_world_kill_xp", "OperationId,CharacterId")
    });

    private static IReadOnlyList<ColumnRequirement> BuildColumns()
    {
        var result = new List<ColumnRequirement>();
        void Add(string table, string type, string names, bool? unsigned = null)
        {
            result.AddRange(names.Split(' ').Select(name => new ColumnRequirement(table, name, type, unsigned)));
        }
        Add("characters", "int", "Id Playfield");
        Add("characters", "varchar", "Name FirstName LastName Username");
        Add("characters", "float", "X Y Z HeadingW HeadingX HeadingY HeadingZ");
        Add("characters", "smallint", "Online");
        Add("stats", "int", "Type Instance StatId StatValue");
        Add("charactersuploadednanos", "int", "CharacterId NanoId");
        Add("charactersactivenanos", "int", "Id CharacterId NanoInstance DurationCentiseconds", false);
        Add("charactersactivenanos", "int", "NanoId Strain", true);
        Add("charactersactivenanos", "bigint", "ExpiresAtUtcTicks", false);
        Add("itemnames", "int", "Id");
        Add("itemnames", "varchar", "Name");
        Add("item_instances", "int", "InstanceId ContainerType ContainerInstance ContainerPlacement ItemType LowId HighId Quality StackCount", false);
        Add("item_instances", "tinyint", "Source", true);
        Add("item_instances", "bigint", "ExpiresAtUtcTicks", false);
        Add("item_instance_id_sequence", "tinyint", "Id", false);
        Add("item_instance_id_sequence", "int", "NextInstanceId", false);
        Add("schema_migrations", "varchar", "MigrationName");
        Add("schema_migrations", "datetime", "AppliedAtUtc");
        Add("world_spawn_lifecycle", "int", "Playfield Instance SuccessorLevel Health", false);
        Add("world_spawn_lifecycle", "varchar", "Placement SuccessorHash");
        Add("world_spawn_lifecycle", "bigint", "Version Cycle DeadlineUtcTicks", false);
        Add("world_spawn_lifecycle", "binary", "OperationId");
        Add("world_spawn_lifecycle", "tinyint", "Phase", true);
        Add("world_spawn_lifecycle", "mediumtext", "Damage");
        Add("world_spawn_corpses", "int", "CorpseId Playfield Instance Credits", false);
        Add("world_spawn_corpses", "binary", "OperationId");
        Add("world_spawn_corpses", "bigint", "ExpiresAtUtcTicks", false);
        Add("world_spawn_corpses", "tinyint", "Opened", true);
        Add("world_spawn_corpses", "mediumtext", "Appearance");
        Add("character_world_kill_xp", "bigint", "QueueId", false);
        Add("character_world_kill_xp", "int", "CharacterId", false);
        Add("character_world_kill_xp", "binary", "OperationId");
        Add("character_world_kill_xp", "mediumtext", "AwardGrants");
        Add("missionrewardledger", "int", "CharacterId Status Attempts");
        Add("missionrewardledger", "varchar", "QuestId RewardKey RewardType EffectReference LastError ClaimToken");
        Add("missionrewardledger", "bigint", "AppliedAtUtcTicks CreatedAtUtcTicks UpdatedAtUtcTicks Version ClaimedAtUtcTicks ClaimExpiresAtUtcTicks");
        // Existing authored tables are required baseline dependencies, not migration-owned tables.
        Add("missionstates", "int", "CharacterId State");
        Add("missionstates", "varchar", "QuestId CurrentStepId");
        Add("missionstates", "bigint", "OfferedAtUtcTicks AcceptedAtUtcTicks CompletedAtUtcTicks FailedAtUtcTicks AbandonedAtUtcTicks CreatedAtUtcTicks UpdatedAtUtcTicks Version");
        Add("missionobjectiveprogress", "int", "CharacterId Progress RequiredCount");
        Add("missionobjectiveprogress", "varchar", "QuestId ObjectiveId LastObservationKey");
        Add("missionobjectiveprogress", "bigint", "CreatedAtUtcTicks UpdatedAtUtcTicks Version");
        Add("missionflags", "int", "CharacterId");
        Add("missionflags", "varchar", "QuestId FlagKey Value");
        Add("missionflags", "bigint", "CreatedAtUtcTicks UpdatedAtUtcTicks Version");
        Add("missionaccountflags", "varchar", "AccountKey FlagKey Value SourceQuestId");
        Add("missionaccountflags", "bigint", "CreatedAtUtcTicks UpdatedAtUtcTicks Version");
        Add("missionobjectiveobservations", "int", "CharacterId");
        Add("missionobjectiveobservations", "varchar", "QuestId ObjectiveId ObservationKey EventType SourceIdentity TargetIdentity");
        Add("missionobjectiveobservations", "bigint", "ObservedAtUtcTicks");
        Add("generatedmissionsequences", "varchar", "SequenceName");
        Add("generatedmissionsequences", "int", "NextIdentity MaximumIdentity", false);
        Add("generatedmissionbatches", "varchar", "BatchIdentity");
        Add("generatedmissionbatches", "int", "OwnerId OwnerType RollSeed ResponseNonce Fee TerminalType TerminalInstance TerminalPlayfield LevelSlider GoodBadSlider OrderChaosSlider OpenHiddenSlider PhysicalMysticalSlider HeadOnStealthSlider MoneyExperienceSlider CashBefore CashAfter", false);
        Add("generatedmissionbatches", "bigint", "OfferedAtUtcTicks ExpiresAtUtcTicks", false);
        Add("generatedmissionoffers", "varchar", "BatchIdentity Title");
        Add("generatedmissionoffers", "text", "Description");
        Add("generatedmissionoffers", "char", "FrozenWireSha256");
        Add("generatedmissionoffers", "mediumblob", "FrozenWireBody");
        Add("generatedmissionoffers", "int", "OwnerId OfferIndex OfferType OfferInstance MissionType Quality DestinationType DestinationInstance DestinationPlayfield EntranceType EntranceInstance EntranceLow EntranceHigh CashReward ExperienceReward RewardLowId RewardHighId RewardQuality RewardCount State", false);
        Add("generatedmissionoffers", "float", "DestinationX DestinationY DestinationZ");
        Add("generatedmissionoffers", "bigint", "OfferedAtUtcTicks ExpiresAtUtcTicks Version", false);
        Add("generatedmissionbindings", "varchar", "BundleId");
        Add("generatedmissionbindings", "char", "BundleSha256");
        Add("generatedmissionbindings", "int", "OwnerId OfferType OfferInstance QuestType QuestInstance TeamType TeamInstance KeyInstance BuildingType BuildingInstance LivePlayfield ActivePlayfield ObjectiveType ObjectiveInstance ObjectiveTemplateId ObjectiveInteraction RequiredCount Progress State", false);
        Add("generatedmissionbindings", "bigint", "CleanupCheckpoints AcceptedAtUtcTicks ExpiresAtUtcTicks CompletedAtUtcTicks UpdatedAtUtcTicks Version", false);
        Add("generatedmissionbindings", "int", "TokenProgressPercent TokenClaimLevel TokenClaimSide TokenDisposition TokenCount", false);
        Add("generatedmissionbindings", "bigint", "CompletionFrozenAtUtcTicks", false);
        Add("generatedmissionobservations", "varchar", "ObservationIdentity");
        Add("generatedmissionobservations", "int", "OwnerId QuestType QuestInstance LivePlayfield ObjectiveType ObjectiveInstance ObjectiveTemplateId Interaction", false);
        Add("generatedmissionobservations", "bigint", "ObservedAtUtcTicks", false);
        Add("generatedmissionartifacts", "int", "OwnerId QuestType QuestInstance InstanceId ArtifactRole", false);
        Add("generatedmissionartifacts", "bigint", "CreatedAtUtcTicks", false);
        Add("generatedmissionobjects", "int", "OwnerId QuestType QuestInstance RuntimeType RuntimeInstance CapturedType CapturedInstance Kind TemplateId CurrentHealth MaxHealth Level", false);
        Add("generatedmissionobjects", "float", "X Y Z HeadingX HeadingY HeadingZ HeadingW");
        Add("generatedmissionobjects", "int", "DeathActorId CorpseCredits", false);
        Add("generatedmissionobjects", "tinyint", "IsDead IsOpen IsLocked LootResolved ObjectiveConsumed CorpseClaimed", false);
        Add("generatedmissionobjects", "bigint", "Version UpdatedAtUtcTicks DiedAtUtcTicks CorpseExpiresAtUtcTicks", false);
        Add("characterskilllocks", "int", "CharacterId StatId", false);
        Add("characterskilllocks", "bigint", "ExpiresAtUtcTicks", false);
        Add("characterquests", "int", "CharacterId Source State Progress RequiredCount", false);
        Add("characterquests", "bigint", "AssignedAtUtcTicks UpdatedAtUtcTicks", false);
        Add("characterquests", "varchar", "QuestId");
        Add("generatedquests", "int", "OwnerType OwnerId", false);
        Add("generatedquests", "bigint", "CreatedAtUtcTicks ExpiresAtUtcTicks UpdatedAtUtcTicks", false);
        Add("generatedquests", "varchar", "QuestId");
        Add("generatedquests", "mediumtext", "DefinitionJson AcgBuildingGeneratorJson");
        Add("questdungeonkeys", "int", "KeyInstanceId", false);
        Add("questdungeonkeys", "bigint", "CreatedAtUtcTicks", false);
        Add("questdungeonkeys", "varchar", "QuestId");
        Add("characterperklocks", "int", "CharacterId PerkId", false);
        Add("characterperklocks", "bigint", "ExpiresAtUtcTicks", false);
        Add("characterresearch", "int", "CharacterId ResearchId RemainingXp", false);
        Add("characternanolinelocks", "int", "CharacterId NanoStrain", false);
        Add("characternanolinelocks", "bigint", "ExpiresAtUtcTicks", false);
        Add("characterpetnames", "int", "CharacterId PetType", false);
        Add("characterpetnames", "varchar", "Name", false);
        Add("dailyloginclaims", "bigint", "Id CreatedAtUtcTicks", false);
        Add("dailyloginclaims", "int", "AccountId CharacterId", false);
        Add("dailyloginclaims", "varchar", "ClaimToken");
        Add("dailyloginclaims", "date", "ClaimDateUtc");
        Add("dailyloginclaims", "mediumtext", "StateJson ResultJson");
        Add("dailyloginclaims", "tinyint", "IsLegacyImport", true);
        Add("account_sanctions", "bigint", "SanctionId", false);
        Add("account_sanctions", "int", "AccountId", false);
        Add("account_sanctions", "datetime", "IssuedAtUtc EndsAtUtc LiftedAtUtc");
        Add("account_sanctions", "varchar", "IssuedBy Reason LiftedBy LiftReason");
        Add("org_lockout", "int", "char_id", false);
        Add("org_lockout", "varchar", "char_name");
        Add("org_lockout", "bigint", "seconds_remaining last_updated", false);
        Add("org_anar_pend_kick", "int", "org_id kicked_id kicker_id", false);
        Add("org_anar_pend_kick", "varchar", "kicked_name kicker_name");
        Add("org_anar_pend_kick", "bigint", "requested_at last_updated", false);
        Add("characterplayedborn", "int", "char_id", false);
        Add("characterplayedborn", "varchar", "char_name");
        Add("characterplayedborn", "bigint", "played_sec created_at", false);
        Add("org_member_tax", "int", "char_id org_id", false);
        Add("org_member_tax", "varchar", "char_name");
        Add("org_member_tax", "varchar", "stage", false);
        Add("org_member_tax", "bigint", "next_tax_played debt stage_ends_utc last_updated", false);
        Add("org_vote", "int", "vote_id duration_minutes started_by_id", false);
        Add("org_vote", "int", "org_id", true);
        Add("org_vote", "varchar", "description status stop_reason");
        Add("org_vote", "bigint", "started_utc ends_utc last_updated", false);
        Add("org_vote", "bigint", "closed_utc");
        Add("org_vote_choice", "int", "vote_id", false);
        Add("org_vote_choice", "tinyint", "choice_no", true);
        Add("org_vote_choice", "varchar", "label");
        Add("org_vote_member", "int", "vote_id char_id", false);
        Add("org_vote_member", "varchar", "char_name");
        Add("org_vote_member", "tinyint", "choice_no", true);
        Add("org_vote_member", "bigint", "cast_at");
        Add("character_bio_meta", "int", "id_char", true);
        Add("org_stats_meta", "int", "id_org", true);
        Add("org_online_meta", "int", "id_org", true);
        Add("character_bio_meta", "datetime", "last_updated");
        Add("org_stats_meta", "datetime", "last_updated");
        Add("org_online_meta", "datetime", "last_updated");
        Add("login", "int", "Id Flags");
        Add("login", "varchar", "Username");
        return result.AsReadOnly();
    }
}
