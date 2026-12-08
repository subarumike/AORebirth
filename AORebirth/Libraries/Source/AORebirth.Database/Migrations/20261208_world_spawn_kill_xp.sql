CREATE TABLE IF NOT EXISTS character_world_kill_xp (
    QueueId BIGINT NOT NULL AUTO_INCREMENT,
    OperationId BINARY(16) NOT NULL,
    CharacterId INT NOT NULL,
    AwardGrants MEDIUMTEXT NOT NULL,
    PRIMARY KEY (QueueId),
    UNIQUE KEY UX_character_world_kill_xp_operation (OperationId, CharacterId),
    KEY IX_character_world_kill_xp_recipient (CharacterId, QueueId),
    CONSTRAINT FK_character_world_kill_xp_character FOREIGN KEY (CharacterId) REFERENCES characters (Id) ON DELETE CASCADE,
    CONSTRAINT CK_character_world_kill_xp_grants CHECK (JSON_VALID(AwardGrants))
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_bin;

DROP PROCEDURE IF EXISTS aorebirth_world_spawn_corpse_expiry_index;
CREATE PROCEDURE aorebirth_world_spawn_corpse_expiry_index()
BEGIN
    IF NOT EXISTS (SELECT 1 FROM information_schema.STATISTICS WHERE TABLE_SCHEMA=DATABASE()
        AND TABLE_NAME='world_spawn_corpses' AND INDEX_NAME='IX_world_spawn_corpse_expiry') THEN
        ALTER TABLE world_spawn_corpses ADD KEY IX_world_spawn_corpse_expiry (ExpiresAtUtcTicks, CorpseId);
    END IF;
END;
CALL aorebirth_world_spawn_corpse_expiry_index();
DROP PROCEDURE aorebirth_world_spawn_corpse_expiry_index;
