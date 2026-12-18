-- Reconciliation tables (module owner: Member 3). Names follow docs/design/er-diagram.mmd with these changes
-- (see docs/adr/0003): billers are referred to by biller_code and payments by payment_reference, with no foreign
-- keys to other services' tables; reconciliation_payments is a copy of the payments built from the payment events.

IF OBJECT_ID(N'reconciliation_payments', N'U') IS NULL
CREATE TABLE reconciliation_payments (
    reference VARCHAR(100) NOT NULL,
    biller_code VARCHAR(50) NOT NULL,
    amount DECIMAL(14, 2) NOT NULL,
    status VARCHAR(20) NOT NULL,
    payment_date DATE NOT NULL,
    last_event_at DATETIME2 NOT NULL,
    CONSTRAINT pk_reconciliation_payments PRIMARY KEY (reference),
    CONSTRAINT ck_reconciliation_payments_status CHECK (status IN ('COMPLETED', 'FAILED', 'UNKNOWN'))
);

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'ix_reconciliation_payments_biller_date' AND object_id = OBJECT_ID(N'reconciliation_payments'))
CREATE INDEX ix_reconciliation_payments_biller_date ON reconciliation_payments (biller_code, payment_date);

IF OBJECT_ID(N'settlement_files', N'U') IS NULL
CREATE TABLE settlement_files (
    id UNIQUEIDENTIFIER NOT NULL,
    biller_code VARCHAR(50) NOT NULL,
    settlement_date DATE NOT NULL,
    file_name NVARCHAR(260) NOT NULL,
    received_at DATETIME2 NOT NULL,
    CONSTRAINT pk_settlement_files PRIMARY KEY (id),
    CONSTRAINT uq_settlement_files_biller_date UNIQUE (biller_code, settlement_date)
);

IF OBJECT_ID(N'settlement_records', N'U') IS NULL
CREATE TABLE settlement_records (
    id UNIQUEIDENTIFIER NOT NULL,
    settlement_file_id UNIQUEIDENTIFIER NOT NULL,
    payment_reference VARCHAR(100) NOT NULL,
    amount DECIMAL(14, 2) NOT NULL,
    biller_status VARCHAR(20) NOT NULL,
    transaction_date DATE NULL,
    CONSTRAINT pk_settlement_records PRIMARY KEY (id),
    CONSTRAINT fk_settlement_records_file FOREIGN KEY (settlement_file_id) REFERENCES settlement_files (id) ON DELETE CASCADE,
    CONSTRAINT ck_settlement_records_status CHECK (biller_status IN ('SUCCESS', 'FAILED'))
);

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'ix_settlement_records_file' AND object_id = OBJECT_ID(N'settlement_records'))
CREATE INDEX ix_settlement_records_file ON settlement_records (settlement_file_id);

IF OBJECT_ID(N'reconciliation_reports', N'U') IS NULL
CREATE TABLE reconciliation_reports (
    id UNIQUEIDENTIFIER NOT NULL,
    settlement_file_id UNIQUEIDENTIFIER NOT NULL,
    report_date DATE NOT NULL,
    status VARCHAR(20) NOT NULL,
    matched_count INT NOT NULL,
    difference_count INT NOT NULL,
    error_message NVARCHAR(500) NULL,
    created_at DATETIME2 NOT NULL,
    CONSTRAINT pk_reconciliation_reports PRIMARY KEY (id),
    CONSTRAINT uq_reconciliation_reports_file UNIQUE (settlement_file_id),
    CONSTRAINT fk_reconciliation_reports_file FOREIGN KEY (settlement_file_id) REFERENCES settlement_files (id) ON DELETE CASCADE,
    CONSTRAINT ck_reconciliation_reports_status CHECK (status IN ('COMPLETE', 'INCOMPLETE'))
);

IF OBJECT_ID(N'reconciliation_differences', N'U') IS NULL
CREATE TABLE reconciliation_differences (
    id UNIQUEIDENTIFIER NOT NULL,
    report_id UNIQUEIDENTIFIER NOT NULL,
    payment_reference VARCHAR(100) NULL,
    type VARCHAR(30) NOT NULL,
    details NVARCHAR(500) NOT NULL,
    resolved BIT NOT NULL CONSTRAINT df_reconciliation_differences_resolved DEFAULT 0,
    CONSTRAINT pk_reconciliation_differences PRIMARY KEY (id),
    CONSTRAINT fk_reconciliation_differences_report FOREIGN KEY (report_id) REFERENCES reconciliation_reports (id) ON DELETE CASCADE,
    CONSTRAINT ck_reconciliation_differences_type CHECK (type IN ('MISSING_AT_PAYLINK', 'MISSING_AT_BILLER', 'AMOUNT_MISMATCH', 'STATUS_MISMATCH'))
);

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'ix_reconciliation_differences_report' AND object_id = OBJECT_ID(N'reconciliation_differences'))
CREATE INDEX ix_reconciliation_differences_report ON reconciliation_differences (report_id);

-- Shared with the Notifications service: the "consumer" column tells whose row it is.
IF OBJECT_ID(N'processed_events', N'U') IS NULL
    CREATE TABLE processed_events (
        consumer VARCHAR(100) NOT NULL,
        event_id UNIQUEIDENTIFIER NOT NULL,
        processed_at DATETIME2 NOT NULL CONSTRAINT df_processed_events_processed_at DEFAULT SYSUTCDATETIME(),
        CONSTRAINT pk_processed_events PRIMARY KEY (consumer, event_id)
    );
