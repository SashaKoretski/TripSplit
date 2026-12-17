BEGIN;
INSERT INTO users(id,name,email,google_id) VALUES
('10000000-0000-0000-0000-000000000001','Load','load@example.test','lab-load'),
('10000000-0000-0000-0000-000000000002','Guest','guest@example.test','lab-guest') ON CONFLICT DO NOTHING;
INSERT INTO trips(id,name) VALUES ('20000000-0000-0000-0000-000000000001','Benchmark') ON CONFLICT DO NOTHING;
INSERT INTO trip_participants(trip_id,user_id)
SELECT '20000000-0000-0000-0000-000000000001',id FROM users WHERE google_id IN ('lab-load','lab-guest') ON CONFLICT DO NOTHING;
INSERT INTO expenses(id,trip_id,payer_id,name,value)
SELECT md5('bench'||i)::uuid,'20000000-0000-0000-0000-000000000001','10000000-0000-0000-0000-000000000001','Bench',100
FROM generate_series(1,300) i ON CONFLICT DO NOTHING;
INSERT INTO expense_consumers SELECT md5('bench'||i)::uuid,user_id FROM generate_series(1,300) i,trip_participants
WHERE trip_id='20000000-0000-0000-0000-000000000001' ON CONFLICT DO NOTHING;
COMMIT;
