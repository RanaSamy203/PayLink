IF OBJECT_ID(N'customer_credentials', N'U') IS NULL
CREATE TABLE customer_credentials (
    customer_id UNIQUEIDENTIFIER NOT NULL PRIMARY KEY REFERENCES customers (id),
    email VARCHAR(320) NOT NULL UNIQUE,
    password_hash VARCHAR(88) NOT NULL,
    password_salt VARCHAR(44) NOT NULL,
    created_at DATETIME2 NOT NULL
);
