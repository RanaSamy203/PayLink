-- Biller Catalog tables (module owner: Member 3). Names and columns follow docs/design/er-diagram.mmd.

IF OBJECT_ID(N'billers', N'U') IS NULL
CREATE TABLE billers (
    id UNIQUEIDENTIFIER NOT NULL,
    code VARCHAR(50) NOT NULL,
    name NVARCHAR(200) NOT NULL,
    protocol VARCHAR(20) NOT NULL,
    base_url VARCHAR(500) NOT NULL,
    timeout_seconds INT NOT NULL CONSTRAINT df_billers_timeout_seconds DEFAULT 10,
    active BIT NOT NULL CONSTRAINT df_billers_active DEFAULT 1,
    CONSTRAINT pk_billers PRIMARY KEY (id),
    CONSTRAINT uq_billers_code UNIQUE (code),
    CONSTRAINT ck_billers_protocol CHECK (protocol IN ('REST_JSON', 'SOAP_XML', 'ASYNC_REST', 'BATCH_CSV')),
    CONSTRAINT ck_billers_timeout_seconds CHECK (timeout_seconds > 0)
);

-- fee_rule_id points to fee_rules (Fees module). The foreign key is added by that module's migration.
IF OBJECT_ID(N'biller_services', N'U') IS NULL
CREATE TABLE biller_services (
    id UNIQUEIDENTIFIER NOT NULL,
    biller_id UNIQUEIDENTIFIER NOT NULL,
    fee_rule_id UNIQUEIDENTIFIER NULL,
    name NVARCHAR(200) NOT NULL,
    category VARCHAR(20) NOT NULL,
    min_amount DECIMAL(14, 2) NOT NULL,
    max_amount DECIMAL(14, 2) NOT NULL,
    supports_inquiry BIT NOT NULL,
    active BIT NOT NULL CONSTRAINT df_biller_services_active DEFAULT 1,
    CONSTRAINT pk_biller_services PRIMARY KEY (id),
    CONSTRAINT fk_biller_services_biller FOREIGN KEY (biller_id) REFERENCES billers (id),
    CONSTRAINT ck_biller_services_category CHECK (category IN ('ELECTRICITY', 'WATER', 'MOBILE', 'INTERNET')),
    CONSTRAINT ck_biller_services_amounts CHECK (min_amount > 0 AND max_amount >= min_amount)
);

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'ix_biller_services_biller_id' AND object_id = OBJECT_ID(N'biller_services'))
CREATE INDEX ix_biller_services_biller_id ON biller_services (biller_id);

IF OBJECT_ID(N'service_input_fields', N'U') IS NULL
CREATE TABLE service_input_fields (
    id UNIQUEIDENTIFIER NOT NULL,
    service_id UNIQUEIDENTIFIER NOT NULL,
    name VARCHAR(50) NOT NULL,
    label NVARCHAR(200) NOT NULL,
    validation_regex VARCHAR(500) NULL,
    required BIT NOT NULL CONSTRAINT df_service_input_fields_required DEFAULT 1,
    CONSTRAINT pk_service_input_fields PRIMARY KEY (id),
    CONSTRAINT fk_service_input_fields_service FOREIGN KEY (service_id) REFERENCES biller_services (id) ON DELETE CASCADE,
    CONSTRAINT uq_service_input_fields_name UNIQUE (service_id, name)
);
