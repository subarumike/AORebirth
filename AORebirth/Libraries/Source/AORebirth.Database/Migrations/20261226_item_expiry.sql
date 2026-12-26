DROP PROCEDURE IF EXISTS aorebirth_item_expiry;
CREATE PROCEDURE aorebirth_item_expiry()
BEGIN
    IF NOT EXISTS (SELECT 1 FROM information_schema.COLUMNS WHERE TABLE_SCHEMA=DATABASE()
        AND TABLE_NAME='item_instances' AND COLUMN_NAME='ExpiresAtUtcTicks') THEN
        ALTER TABLE item_instances ADD COLUMN ExpiresAtUtcTicks BIGINT NULL DEFAULT NULL;
    END IF;
END;
CALL aorebirth_item_expiry();
DROP PROCEDURE aorebirth_item_expiry;
