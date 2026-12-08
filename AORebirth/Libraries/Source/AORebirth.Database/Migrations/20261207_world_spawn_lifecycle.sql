CREATE TABLE IF NOT EXISTS world_spawn_lifecycle (
    Playfield INT NOT NULL,
    Instance INT NOT NULL,
    Placement VARCHAR(160) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
    Version BIGINT NOT NULL,
    OperationId BINARY(16) NOT NULL,
    Cycle BIGINT NOT NULL,
    Phase TINYINT UNSIGNED NOT NULL,
    SuccessorHash VARCHAR(32) CHARACTER SET ascii COLLATE ascii_bin NULL,
    SuccessorLevel INT NULL,
    DeadlineUtcTicks BIGINT NULL,
    Health INT NULL,
    Damage MEDIUMTEXT NULL,
    PRIMARY KEY (Playfield, Instance, Placement),
    CONSTRAINT CK_world_spawn_scope CHECK (Playfield > 0 AND Instance > 0 AND Placement <> ''),
    CONSTRAINT CK_world_spawn_version CHECK (Version > 0 AND Cycle > 0),
    CONSTRAINT CK_world_spawn_phase CHECK (
        (Phase = 0 AND DeadlineUtcTicks IS NULL AND SuccessorHash IS NULL AND SuccessorLevel IS NULL)
        OR (Phase = 1 AND DeadlineUtcTicks IS NOT NULL AND SuccessorHash IS NOT NULL
            AND SuccessorLevel IS NOT NULL AND SuccessorLevel > 0)
        OR (Phase = 2 AND SuccessorHash IS NOT NULL AND SuccessorLevel IS NOT NULL AND SuccessorLevel > 0)
        OR (Phase = 3 AND DeadlineUtcTicks IS NOT NULL AND SuccessorHash IS NULL AND SuccessorLevel IS NULL)
    ),
    CONSTRAINT CK_world_spawn_deadline CHECK (DeadlineUtcTicks IS NULL OR DeadlineUtcTicks > 0),
    CONSTRAINT CK_world_spawn_progress CHECK (
        (Health IS NULL OR (Phase = 2 AND Health > 0))
        AND (Damage IS NULL OR (Phase = 2 AND Health IS NOT NULL AND JSON_VALID(Damage)))
    )
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_bin;
