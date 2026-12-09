-- A rollback must preserve unpaid character progression.
DELIMITER $$
DROP PROCEDURE IF EXISTS aorebirth_world_spawn_kill_xp_empty_rollback$$
CREATE PROCEDURE aorebirth_world_spawn_kill_xp_empty_rollback()
BEGIN
    IF EXISTS (SELECT 1 FROM character_world_kill_xp LIMIT 1) THEN
        SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'World kill XP rollback refused: pending character awards exist';
    END IF;
    IF EXISTS (SELECT 1 FROM information_schema.STATISTICS WHERE TABLE_SCHEMA=DATABASE()
        AND TABLE_NAME='world_spawn_corpses' AND INDEX_NAME='IX_world_spawn_corpse_expiry') THEN
        ALTER TABLE world_spawn_corpses DROP KEY IX_world_spawn_corpse_expiry;
    END IF;
    DROP TABLE character_world_kill_xp;
    DELETE FROM schema_migrations WHERE MigrationName='20261208_world_spawn_kill_xp.sql';
END$$
CALL aorebirth_world_spawn_kill_xp_empty_rollback()$$
DROP PROCEDURE aorebirth_world_spawn_kill_xp_empty_rollback$$
DELIMITER ;
