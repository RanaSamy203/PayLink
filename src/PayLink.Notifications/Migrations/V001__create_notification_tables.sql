-- Notifications tables (module owner: Member 3). Names follow docs/design/er-diagram.mmd.
-- notifications.payment_id has no foreign key: payments belong to another service (see docs/adr/0003).

IF OBJECT_ID(N'message_templates', N'U') IS NULL
CREATE TABLE message_templates (
    code VARCHAR(100) NOT NULL,
    channel VARCHAR(10) NOT NULL,
    [event] VARCHAR(20) NOT NULL,
    [text] NVARCHAR(500) NOT NULL,
    CONSTRAINT pk_message_templates PRIMARY KEY (code),
    CONSTRAINT uq_message_templates_channel_event UNIQUE (channel, [event]),
    CONSTRAINT ck_message_templates_channel CHECK (channel IN ('SMS', 'EMAIL', 'PUSH')),
    CONSTRAINT ck_message_templates_event CHECK ([event] IN ('COMPLETED', 'FAILED', 'PROCESSING'))
);

IF OBJECT_ID(N'notifications', N'U') IS NULL
CREATE TABLE notifications (
    id UNIQUEIDENTIFIER NOT NULL,
    payment_id UNIQUEIDENTIFIER NULL,
    template_code VARCHAR(100) NOT NULL,
    channel VARCHAR(10) NOT NULL,
    [event] VARCHAR(20) NOT NULL,
    recipient NVARCHAR(200) NOT NULL,
    body NVARCHAR(1000) NOT NULL,
    status VARCHAR(20) NOT NULL,
    attempts INT NOT NULL CONSTRAINT df_notifications_attempts DEFAULT 0,
    next_retry_at DATETIME2 NULL,
    created_at DATETIME2 NOT NULL CONSTRAINT df_notifications_created_at DEFAULT SYSUTCDATETIME(),
    CONSTRAINT pk_notifications PRIMARY KEY (id),
    CONSTRAINT fk_notifications_template FOREIGN KEY (template_code) REFERENCES message_templates (code),
    CONSTRAINT ck_notifications_channel CHECK (channel IN ('SMS', 'EMAIL', 'PUSH')),
    CONSTRAINT ck_notifications_event CHECK ([event] IN ('COMPLETED', 'FAILED', 'PROCESSING')),
    CONSTRAINT ck_notifications_status CHECK (status IN ('PENDING', 'DELIVERED', 'UNDELIVERED')),
    CONSTRAINT ck_notifications_attempts CHECK (attempts BETWEEN 0 AND 4)
);

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'ix_notifications_payment_id' AND object_id = OBJECT_ID(N'notifications'))
CREATE INDEX ix_notifications_payment_id ON notifications (payment_id);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'ix_notifications_retry' AND object_id = OBJECT_ID(N'notifications'))
CREATE INDEX ix_notifications_retry ON notifications (status, next_retry_at);

-- Shared with the Reconciliation service: the "consumer" column tells whose row it is.
IF OBJECT_ID(N'processed_events', N'U') IS NULL
    CREATE TABLE processed_events (
        consumer VARCHAR(100) NOT NULL,
        event_id UNIQUEIDENTIFIER NOT NULL,
        processed_at DATETIME2 NOT NULL CONSTRAINT df_processed_events_processed_at DEFAULT SYSUTCDATETIME(),
        CONSTRAINT pk_processed_events PRIMARY KEY (consumer, event_id)
    );
