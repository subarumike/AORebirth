-- Retain pending remains and their loot across binary rollback. Removing the owner
-- table while any rows exist would discard entitlement and orphan container items.
DELIMITER $$
DROP PROCEDURE IF EXISTS aorebirth_world_spawn_corpses_empty_rollback$$
CREATE PROCEDURE aorebirth_world_spawn_corpses_empty_rollback()
BEGIN
    IF EXISTS (SELECT 1 FROM world_spawn_corpses LIMIT 1) THEN
        SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'World spawn corpse rollback refused: preserve outstanding remains';
    END IF;
    DROP TABLE world_spawn_corpses;
    DELETE FROM schema_migrations WHERE MigrationName='20261208_world_spawn_corpses.sql';
END$$
CALL aorebirth_world_spawn_corpses_empty_rollback()$$
DROP PROCEDURE aorebirth_world_spawn_corpses_empty_rollback$$
DELIMITER ;
