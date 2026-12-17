CREATE TABLE IF NOT EXISTS shares (
    id TEXT PRIMARY KEY,
    box BLOB NOT NULL,
    size INTEGER NOT NULL,
    created INTEGER NOT NULL
);

CREATE INDEX IF NOT EXISTS shares_created ON shares (created);

-- A running total, so making room never has to read every row.
CREATE TABLE IF NOT EXISTS usage (
    one INTEGER PRIMARY KEY CHECK (one = 1),
    bytes INTEGER NOT NULL
);

INSERT OR IGNORE INTO usage (one, bytes) VALUES (1, 0);

CREATE TRIGGER IF NOT EXISTS shares_added AFTER INSERT ON shares
BEGIN
    UPDATE usage SET bytes = bytes + NEW.size;
END;

CREATE TRIGGER IF NOT EXISTS shares_removed AFTER DELETE ON shares
BEGIN
    UPDATE usage SET bytes = bytes - OLD.size;
END;
