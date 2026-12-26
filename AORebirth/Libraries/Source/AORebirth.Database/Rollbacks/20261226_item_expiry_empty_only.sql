-- Quiesce inventory writers first. Never turn a live timed item into permanent equipment.
DELIMITER $$
DROP PROCEDURE IF EXISTS aorebirth_item_expiry_rollback$$
CREATE PROCEDURE aorebirth_item_expiry_rollback()
BEGIN
    IF EXISTS (SELECT 1 FROM item_instances WHERE ExpiresAtUtcTicks IS NOT NULL AND ContainerType <> 0 LIMIT 1) THEN
        SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'Expiry rollback refused while timed items exist';
    END IF;
    ALTER TABLE item_instances DROP COLUMN ExpiresAtUtcTicks;
    DELETE FROM schema_migrations WHERE MigrationName='20261226_item_expiry.sql';
END$$
CALL aorebirth_item_expiry_rollback()$$
DROP PROCEDURE aorebirth_item_expiry_rollback$$
DELIMITER ;
