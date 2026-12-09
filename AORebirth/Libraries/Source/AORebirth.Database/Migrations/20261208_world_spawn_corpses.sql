CREATE TABLE IF NOT EXISTS world_spawn_corpses (
    CorpseId INT NOT NULL,
    Playfield INT NOT NULL,
    Instance INT NOT NULL,
    OperationId BINARY(16) NOT NULL,
    ExpiresAtUtcTicks BIGINT NOT NULL,
    Credits INT NOT NULL,
    Opened TINYINT UNSIGNED NOT NULL DEFAULT 0,
    Appearance MEDIUMTEXT NOT NULL,
    PRIMARY KEY (CorpseId),
    UNIQUE KEY UX_world_spawn_corpse_operation (OperationId),
    KEY IX_world_spawn_corpse_scope_expiry (Playfield, Instance, ExpiresAtUtcTicks),
    CONSTRAINT CK_world_spawn_corpse_scope CHECK (CorpseId > 0 AND Playfield > 0 AND Instance > 0),
    CONSTRAINT CK_world_spawn_corpse_open CHECK (ExpiresAtUtcTicks > 0 AND Credits >= 0 AND Opened IN (0, 1)
        AND (Opened = 0 OR Credits = 0)),
    CONSTRAINT CK_world_spawn_corpse_appearance CHECK (JSON_VALID(Appearance))
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_bin;
