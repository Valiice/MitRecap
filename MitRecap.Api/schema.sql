CREATE TABLE IF NOT EXISTS shares (
    id TEXT PRIMARY KEY,
    box BLOB NOT NULL,
    size INTEGER NOT NULL,
    created INTEGER NOT NULL
);

CREATE INDEX IF NOT EXISTS shares_created ON shares (created);

CREATE TABLE IF NOT EXISTS usage (
    one INTEGER PRIMARY KEY CHECK (one = 1),
    bytes INTEGER NOT NULL
);

INSERT OR IGNORE INTO usage (one, bytes) VALUES (1, 0);

CREATE TABLE IF NOT EXISTS quota (
    day INTEGER NOT NULL,
    network TEXT NOT NULL,
    bytes INTEGER NOT NULL,
    PRIMARY KEY (day, network)
);

DROP TABLE IF EXISTS daily;
DROP TABLE IF EXISTS salts;

CREATE TRIGGER IF NOT EXISTS shares_added AFTER INSERT ON shares
BEGIN
    UPDATE usage SET bytes = bytes + NEW.size;
END;

CREATE TRIGGER IF NOT EXISTS shares_removed AFTER DELETE ON shares
BEGIN
    UPDATE usage SET bytes = bytes - OLD.size;
END;
