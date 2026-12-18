IF OBJECT_ID(N'wallets', N'U') IS NULL
CREATE TABLE wallets (
    id UNIQUEIDENTIFIER NOT NULL PRIMARY KEY,
    type VARCHAR(20) NOT NULL CHECK (type IN ('CUSTOMER', 'AGENT', 'PAYLINK_FEES')),
    version INT NOT NULL
);

IF OBJECT_ID(N'customers', N'U') IS NULL
CREATE TABLE customers (
    id UNIQUEIDENTIFIER NOT NULL PRIMARY KEY,
    wallet_id UNIQUEIDENTIFIER NOT NULL UNIQUE REFERENCES wallets (id),
    full_name NVARCHAR(200) NOT NULL,
    phone NVARCHAR(20) NOT NULL UNIQUE,
    verification_level VARCHAR(10) NOT NULL CHECK (verification_level IN ('BASIC', 'VERIFIED')),
    status VARCHAR(10) NOT NULL CHECK (status IN ('ACTIVE', 'BLOCKED'))
);

IF OBJECT_ID(N'agents', N'U') IS NULL
CREATE TABLE agents (
    id UNIQUEIDENTIFIER NOT NULL PRIMARY KEY,
    wallet_id UNIQUEIDENTIFIER NOT NULL UNIQUE REFERENCES wallets (id),
    full_name NVARCHAR(200) NOT NULL,
    phone NVARCHAR(20) NOT NULL UNIQUE,
    status VARCHAR(10) NOT NULL CHECK (status IN ('ACTIVE', 'BLOCKED'))
);

IF OBJECT_ID(N'ledger_entries', N'U') IS NULL
CREATE TABLE ledger_entries (
    id UNIQUEIDENTIFIER NOT NULL PRIMARY KEY,
    wallet_id UNIQUEIDENTIFIER NOT NULL REFERENCES wallets (id),
    payment_id UNIQUEIDENTIFIER NULL,
    amount DECIMAL(14,2) NOT NULL,
    bucket VARCHAR(10) NOT NULL CHECK (bucket IN ('AVAILABLE', 'HELD')),
    entry_type VARCHAR(20) NOT NULL,
    description NVARCHAR(500) NOT NULL,
    operation_key NVARCHAR(200) NOT NULL UNIQUE,
    created_at DATETIME2 NOT NULL
);

IF OBJECT_ID(N'ledger_entries', N'U') IS NOT NULL
BEGIN
    IF EXISTS (
        SELECT 1
        FROM sys.columns c
        JOIN sys.types t ON c.user_type_id = t.user_type_id
        WHERE c.object_id = OBJECT_ID(N'ledger_entries')
          AND c.name = N'bucket'
          AND (t.name IN (N'nvarchar', N'nchar', N'text', N'ntext') OR c.max_length = -1)
    )
    BEGIN
        IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'ix_ledger_wallet' AND object_id = OBJECT_ID(N'ledger_entries'))
            DROP INDEX ix_ledger_wallet ON ledger_entries;

        ALTER TABLE ledger_entries ALTER COLUMN bucket VARCHAR(10) NOT NULL;

        IF NOT EXISTS (
            SELECT 1
            FROM sys.check_constraints
            WHERE parent_object_id = OBJECT_ID(N'ledger_entries')
              AND name = N'ck_ledger_entries_bucket'
        )
            ALTER TABLE ledger_entries ADD CONSTRAINT ck_ledger_entries_bucket CHECK (bucket IN ('AVAILABLE', 'HELD'));
    END
END
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'ix_ledger_wallet' AND object_id = OBJECT_ID(N'ledger_entries'))
CREATE INDEX ix_ledger_wallet ON ledger_entries (wallet_id, bucket) INCLUDE (amount);

IF OBJECT_ID(N'holds', N'U') IS NULL
CREATE TABLE holds (
    id UNIQUEIDENTIFIER NOT NULL PRIMARY KEY,
    wallet_id UNIQUEIDENTIFIER NOT NULL REFERENCES wallets (id),
    payment_id UNIQUEIDENTIFIER NOT NULL UNIQUE,
    agent_id UNIQUEIDENTIFIER NULL REFERENCES agents (id),
    bill_amount DECIMAL(14,2) NOT NULL,
    fee DECIMAL(14,2) NOT NULL,
    status VARCHAR(10) NOT NULL CHECK (status IN ('ACTIVE', 'CAPTURED', 'RELEASED')),
    created_at DATETIME2 NOT NULL
);

IF OBJECT_ID(N'fee_rules', N'U') IS NULL
CREATE TABLE fee_rules (
    id UNIQUEIDENTIFIER NOT NULL PRIMARY KEY,
    category VARCHAR(20) NOT NULL,
    rule_type VARCHAR(20) NOT NULL CHECK (rule_type IN ('FIXED', 'PERCENTAGE', 'TIERED')),
    fixed_fee DECIMAL(14,2) NOT NULL DEFAULT 0,
    rate DECIMAL(14,4) NOT NULL DEFAULT 0,
    minimum_fee DECIMAL(14,2) NOT NULL DEFAULT 0
);

IF OBJECT_ID(N'fee_tiers', N'U') IS NULL
CREATE TABLE fee_tiers (
    id UNIQUEIDENTIFIER NOT NULL PRIMARY KEY,
    fee_rule_id UNIQUEIDENTIFIER NOT NULL REFERENCES fee_rules (id),
    up_to_amount DECIMAL(14,2) NULL,
    fee DECIMAL(14,2) NOT NULL
);

IF OBJECT_ID(N'promotions', N'U') IS NULL
CREATE TABLE promotions (
    id UNIQUEIDENTIFIER NOT NULL PRIMARY KEY,
    biller_id UNIQUEIDENTIFIER NOT NULL,
    starts_at DATETIME2 NOT NULL,
    ends_at DATETIME2 NOT NULL
);

IF NOT EXISTS (SELECT 1 FROM wallets WHERE id = 'D1000000-0000-0000-0000-000000000001')
INSERT INTO wallets (id, type, version) VALUES ('D1000000-0000-0000-0000-000000000001', 'PAYLINK_FEES', 0);

IF NOT EXISTS (SELECT 1 FROM fee_rules WHERE id = 'E1000000-0000-0000-0000-000000000001')
INSERT INTO fee_rules (id, category, rule_type, fixed_fee, rate, minimum_fee) VALUES ('E1000000-0000-0000-0000-000000000001', 'ELECTRICITY', 'FIXED', 2.50, 0, 0);
IF NOT EXISTS (SELECT 1 FROM fee_rules WHERE id = 'E1000000-0000-0000-0000-000000000002')
INSERT INTO fee_rules (id, category, rule_type, fixed_fee, rate, minimum_fee) VALUES ('E1000000-0000-0000-0000-000000000002', 'WATER', 'FIXED', 2.50, 0, 0);
IF NOT EXISTS (SELECT 1 FROM fee_rules WHERE id = 'E1000000-0000-0000-0000-000000000003')
INSERT INTO fee_rules (id, category, rule_type, fixed_fee, rate, minimum_fee) VALUES ('E1000000-0000-0000-0000-000000000003', 'MOBILE', 'PERCENTAGE', 0, 0.015, 1.00);
IF NOT EXISTS (SELECT 1 FROM fee_rules WHERE id = 'E1000000-0000-0000-0000-000000000004')
INSERT INTO fee_rules (id, category, rule_type, fixed_fee, rate, minimum_fee) VALUES ('E1000000-0000-0000-0000-000000000004', 'INTERNET', 'TIERED', 0, 0, 0);

IF NOT EXISTS (SELECT 1 FROM fee_tiers WHERE id = 'F1000000-0000-0000-0000-000000000001')
INSERT INTO fee_tiers (id, fee_rule_id, up_to_amount, fee) VALUES ('F1000000-0000-0000-0000-000000000001', 'E1000000-0000-0000-0000-000000000004', 200.00, 2.00);
IF NOT EXISTS (SELECT 1 FROM fee_tiers WHERE id = 'F1000000-0000-0000-0000-000000000002')
INSERT INTO fee_tiers (id, fee_rule_id, up_to_amount, fee) VALUES ('F1000000-0000-0000-0000-000000000002', 'E1000000-0000-0000-0000-000000000004', NULL, 4.00);
