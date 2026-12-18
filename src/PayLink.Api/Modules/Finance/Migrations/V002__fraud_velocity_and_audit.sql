IF OBJECT_ID(N'fraud_velocity_states', N'U') IS NULL
CREATE TABLE fraud_velocity_states (
    customer_id UNIQUEIDENTIFIER NOT NULL PRIMARY KEY REFERENCES customers (id),
    blocked_until DATETIME2 NULL
);

IF OBJECT_ID(N'fraud_payment_attempts', N'U') IS NULL
CREATE TABLE fraud_payment_attempts (
    id UNIQUEIDENTIFIER NOT NULL PRIMARY KEY,
    customer_id UNIQUEIDENTIFIER NOT NULL REFERENCES customers (id),
    wallet_id UNIQUEIDENTIFIER NOT NULL REFERENCES wallets (id),
    payment_id UNIQUEIDENTIFIER NOT NULL UNIQUE,
    agent_id UNIQUEIDENTIFIER NULL REFERENCES agents (id),
    bill_amount DECIMAL(14,2) NOT NULL,
    fee DECIMAL(14,2) NOT NULL,
    attempted_at DATETIME2 NOT NULL,
    rejection_reason NVARCHAR(200) NULL
);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'ix_fraud_attempt_customer_time' AND object_id = OBJECT_ID(N'fraud_payment_attempts'))
CREATE INDEX ix_fraud_attempt_customer_time ON fraud_payment_attempts (customer_id, attempted_at);

IF OBJECT_ID(N'transactions', N'U') IS NULL
CREATE TABLE transactions (
    id UNIQUEIDENTIFIER NOT NULL PRIMARY KEY,
    wallet_id UNIQUEIDENTIFIER NOT NULL REFERENCES wallets (id),
    payment_id UNIQUEIDENTIFIER NULL,
    type VARCHAR(20) NOT NULL CHECK (type IN ('TOP_UP', 'HOLD', 'CAPTURE', 'RELEASE')),
    amount DECIMAL(14,2) NOT NULL CHECK (amount > 0),
    operation_key NVARCHAR(200) NOT NULL UNIQUE,
    created_at DATETIME2 NOT NULL
);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'ix_transactions_wallet_time' AND object_id = OBJECT_ID(N'transactions'))
CREATE INDEX ix_transactions_wallet_time ON transactions (wallet_id, created_at);

IF OBJECT_ID(N'audit_logs', N'U') IS NULL
CREATE TABLE audit_logs (
    id UNIQUEIDENTIFIER NOT NULL PRIMARY KEY,
    event_id UNIQUEIDENTIFIER NOT NULL UNIQUE,
    actor_id UNIQUEIDENTIFIER NOT NULL,
    occurred_at DATETIME2 NOT NULL,
    action NVARCHAR(100) NOT NULL,
    entity_type NVARCHAR(100) NOT NULL,
    entity_id UNIQUEIDENTIFIER NOT NULL,
    details NVARCHAR(1000) NOT NULL,
    reason NVARCHAR(1000) NOT NULL
);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'ix_audit_logs_entity_time' AND object_id = OBJECT_ID(N'audit_logs'))
CREATE INDEX ix_audit_logs_entity_time ON audit_logs (entity_type, entity_id, occurred_at);

IF OBJECT_ID(N'trg_audit_logs_append_only', N'TR') IS NULL
EXEC(N'CREATE TRIGGER trg_audit_logs_append_only
ON audit_logs
INSTEAD OF UPDATE, DELETE
AS
BEGIN
    THROW 51000, ''Audit logs are append-only.'', 1;
END');
