-- Binary rollback retains the lifecycle records. Dropping a populated table could
-- reopen completed cycles, so this reverse migration is for empty, stopped databases.
DELIMITER $$
DROP PROCEDURE IF EXISTS aorebirth_world_spawn_lifecycle_empty_rollback$$
CREATE PROCEDURE aorebirth_world_spawn_lifecycle_empty_rollback()
BEGIN
    IF EXISTS (SELECT 1 FROM world_spawn_lifecycle LIMIT 1) THEN
        SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'World spawn rollback refused: preserve populated lifecycle records';
    END IF;
    DROP TABLE world_spawn_lifecycle;
    DELETE FROM schema_migrations WHERE MigrationName='20261207_world_spawn_lifecycle.sql';
END$$
CALL aorebirth_world_spawn_lifecycle_empty_rollback()$$
DROP PROCEDURE aorebirth_world_spawn_lifecycle_empty_rollback$$
DELIMITER ;
