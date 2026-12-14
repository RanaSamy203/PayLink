-- Message templates for the three payment results. Placeholders: {reference} {amount} {biller} {reason}.

IF NOT EXISTS (SELECT 1 FROM message_templates WHERE code = 'PAYMENT_COMPLETED_SMS')
    INSERT INTO message_templates (code, channel, [event], [text])
    VALUES ('PAYMENT_COMPLETED_SMS', 'SMS', 'COMPLETED', N'PayLink: your payment {reference} of {amount} EGP to {biller} was completed successfully.');

IF NOT EXISTS (SELECT 1 FROM message_templates WHERE code = 'PAYMENT_COMPLETED_PUSH')
    INSERT INTO message_templates (code, channel, [event], [text])
    VALUES ('PAYMENT_COMPLETED_PUSH', 'PUSH', 'COMPLETED', N'Payment completed: {amount} EGP to {biller} (ref {reference}).');

IF NOT EXISTS (SELECT 1 FROM message_templates WHERE code = 'PAYMENT_FAILED_SMS')
    INSERT INTO message_templates (code, channel, [event], [text])
    VALUES ('PAYMENT_FAILED_SMS', 'SMS', 'FAILED', N'PayLink: your payment {reference} of {amount} EGP to {biller} failed. Reason: {reason}. The held amount is returned to your wallet.');

IF NOT EXISTS (SELECT 1 FROM message_templates WHERE code = 'PAYMENT_FAILED_PUSH')
    INSERT INTO message_templates (code, channel, [event], [text])
    VALUES ('PAYMENT_FAILED_PUSH', 'PUSH', 'FAILED', N'Payment failed: {amount} EGP to {biller} (ref {reference}). {reason}');

IF NOT EXISTS (SELECT 1 FROM message_templates WHERE code = 'PAYMENT_PROCESSING_SMS')
    INSERT INTO message_templates (code, channel, [event], [text])
    VALUES ('PAYMENT_PROCESSING_SMS', 'SMS', 'PROCESSING', N'PayLink: your payment {reference} of {amount} EGP to {biller} is being processed. We will tell you the result.');

IF NOT EXISTS (SELECT 1 FROM message_templates WHERE code = 'PAYMENT_PROCESSING_PUSH')
    INSERT INTO message_templates (code, channel, [event], [text])
    VALUES ('PAYMENT_PROCESSING_PUSH', 'PUSH', 'PROCESSING', N'Payment in progress: {amount} EGP to {biller} (ref {reference}).');
