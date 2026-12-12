-- Seed data for the three mock billers of the brief. The ids are fixed so other modules and tests can refer to them.
-- The base URLs are the names of the mock-biller containers in docker-compose.yml.

IF NOT EXISTS (SELECT 1 FROM billers WHERE code = 'ELECTROCO')
    INSERT INTO billers (id, code, name, protocol, base_url, timeout_seconds, active)
    VALUES ('A1000000-0000-0000-0000-000000000001', 'ELECTROCO', N'ElectroCo', 'REST_JSON', 'http://electroco-mock:8080', 10, 1);

IF NOT EXISTS (SELECT 1 FROM billers WHERE code = 'AQUACO')
    INSERT INTO billers (id, code, name, protocol, base_url, timeout_seconds, active)
    VALUES ('A1000000-0000-0000-0000-000000000002', 'AQUACO', N'AquaCo', 'SOAP_XML', 'http://aquaco-mock:8080', 10, 1);

IF NOT EXISTS (SELECT 1 FROM billers WHERE code = 'TOPUPNET')
    INSERT INTO billers (id, code, name, protocol, base_url, timeout_seconds, active)
    VALUES ('A1000000-0000-0000-0000-000000000003', 'TOPUPNET', N'TopUpNet', 'ASYNC_REST', 'http://topupnet-mock:8080', 10, 1);

IF NOT EXISTS (SELECT 1 FROM biller_services WHERE id = 'B1000000-0000-0000-0000-000000000001')
    INSERT INTO biller_services (id, biller_id, fee_rule_id, name, category, min_amount, max_amount, supports_inquiry, active)
    VALUES ('B1000000-0000-0000-0000-000000000001', 'A1000000-0000-0000-0000-000000000001', NULL, N'Electricity bill', 'ELECTRICITY', 5.00, 10000.00, 1, 1);

IF NOT EXISTS (SELECT 1 FROM biller_services WHERE id = 'B1000000-0000-0000-0000-000000000002')
    INSERT INTO biller_services (id, biller_id, fee_rule_id, name, category, min_amount, max_amount, supports_inquiry, active)
    VALUES ('B1000000-0000-0000-0000-000000000002', 'A1000000-0000-0000-0000-000000000002', NULL, N'Water bill', 'WATER', 5.00, 10000.00, 1, 1);

IF NOT EXISTS (SELECT 1 FROM biller_services WHERE id = 'B1000000-0000-0000-0000-000000000003')
    INSERT INTO biller_services (id, biller_id, fee_rule_id, name, category, min_amount, max_amount, supports_inquiry, active)
    VALUES ('B1000000-0000-0000-0000-000000000003', 'A1000000-0000-0000-0000-000000000003', NULL, N'Mobile top-up', 'MOBILE', 5.00, 10000.00, 0, 1);

IF NOT EXISTS (SELECT 1 FROM service_input_fields WHERE id = 'C1000000-0000-0000-0000-000000000001')
    INSERT INTO service_input_fields (id, service_id, name, label, validation_regex, required)
    VALUES ('C1000000-0000-0000-0000-000000000001', 'B1000000-0000-0000-0000-000000000001', 'meter_number', N'Meter number', '^[0-9]{6,12}$', 1);

IF NOT EXISTS (SELECT 1 FROM service_input_fields WHERE id = 'C1000000-0000-0000-0000-000000000002')
    INSERT INTO service_input_fields (id, service_id, name, label, validation_regex, required)
    VALUES ('C1000000-0000-0000-0000-000000000002', 'B1000000-0000-0000-0000-000000000002', 'account_number', N'Water account number', '^[0-9]{6,12}$', 1);

IF NOT EXISTS (SELECT 1 FROM service_input_fields WHERE id = 'C1000000-0000-0000-0000-000000000003')
    INSERT INTO service_input_fields (id, service_id, name, label, validation_regex, required)
    VALUES ('C1000000-0000-0000-0000-000000000003', 'B1000000-0000-0000-0000-000000000003', 'phone_number', N'Phone number', '^01[0125][0-9]{8}$', 1);
