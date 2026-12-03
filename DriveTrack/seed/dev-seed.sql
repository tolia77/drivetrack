-- DriveTrack development seed.
--
-- Wipes every application table (the EF migration history is kept) and fills it with a small,
-- coherent data set: 14 accounts, 6 vehicles, 5 drivers, 26 deliveries across every status,
-- their timelines, notifications, reviews, chat and shifts. Times are relative to now(), in
-- Kyiv days, so the dashboard looks current whenever the seed is applied.
--
-- Every account signs in with password Qw123456:
--   admin1@test.com .. admin3@test.com            Admin
--   dispatcher1@test.com .. dispatcher3@test.com  Dispatcher
--   driver1@test.com .. driver5@test.com          Driver (driver5 has no vehicle)
--   test1@test.com .. test3@test.com              Client
--
-- No proofs of delivery are seeded: their photos live in object storage. Delivered rows were
-- closed with a note instead, which the proof gate accepts.
--
-- The admin from Admin__Email in .env is removed too; the app recreates it on its next start.
--
-- Apply (from DriveTrack/, stack running):
--   docker exec -i drivetrack-dev-db-1 psql -U drivetrack -d drivetrack -v ON_ERROR_STOP=1 < seed/dev-seed.sql

BEGIN;

-- timeline_entries is append-only by trigger; replica mode skips the trigger for the wipe only.
SET LOCAL session_replication_role = replica;

TRUNCATE
    asp_net_role_claims, asp_net_roles, asp_net_user_claims, asp_net_user_logins,
    asp_net_user_roles, asp_net_user_tokens, asp_net_users, clients, deliveries, drivers,
    messages, notification_attempts, proof_assets, proof_of_deliveries, reviews, shifts,
    timeline_entries, vehicles
    RESTART IDENTITY CASCADE;

SET LOCAL session_replication_role = origin;

-- A Kyiv wall-clock time `day` days from today.
CREATE FUNCTION pg_temp.k(day integer, hm text) RETURNS timestamptz
    LANGUAGE sql STABLE
    AS $$ SELECT (((now() AT TIME ZONE 'Europe/Kyiv')::date + day) + hm::time) AT TIME ZONE 'Europe/Kyiv' $$;

INSERT INTO asp_net_roles (id, name, normalized_name, concurrency_stamp) VALUES
    (1, 'Admin', 'ADMIN', gen_random_uuid()::text),
    (2, 'Dispatcher', 'DISPATCHER', gen_random_uuid()::text),
    (3, 'Driver', 'DRIVER', gen_random_uuid()::text),
    (4, 'Client', 'CLIENT', gen_random_uuid()::text);

INSERT INTO asp_net_users (id, first_name, last_name, user_name, normalized_user_name, email, normalized_email,
    email_confirmed, password_hash, security_stamp, concurrency_stamp, phone_number, phone_number_confirmed,
    two_factor_enabled, lockout_end, lockout_enabled, access_failed_count) VALUES
    (1, 'Олена', 'Ковальчук', 'admin1@test.com', 'ADMIN1@TEST.COM', 'admin1@test.com', 'ADMIN1@TEST.COM',
        false, 'AQAAAAIAAYagAAAAEKQU0OjnVuYPDGN/j57zW2P+yaMLnA6ZWXs+osAuYd1iPefPUMJkQXvzq036HyGAlg==', 'A626PBCBY7CFZNTXR5CYVLNCZBFEYU7Y', gen_random_uuid()::text, NULL, false,
        false, NULL, true, 0),
    (2, 'Андрій', 'Мельник', 'admin2@test.com', 'ADMIN2@TEST.COM', 'admin2@test.com', 'ADMIN2@TEST.COM',
        false, 'AQAAAAIAAYagAAAAEG4NoP9sIV6A8IhmvSWexJIfGT7EMUTI6HweyRgwIg6tC8gW1ogoyBWsyWzfXdxKVw==', 'VWZNHEBUNUYKQVEJQOXHR7V7A6KBNYZF', gen_random_uuid()::text, NULL, false,
        false, NULL, true, 0),
    (3, 'Ірина', 'Бондар', 'admin3@test.com', 'ADMIN3@TEST.COM', 'admin3@test.com', 'ADMIN3@TEST.COM',
        false, 'AQAAAAIAAYagAAAAEMmfVYzOHQPm1kSseeuTvuhhL6MmaXsBwcVcKC0zW826zcXPGTLFGgxp0TLNl3uQfg==', 'SRVASCDBOYHKQWITD5VC2EBHELZGAM2I', gen_random_uuid()::text, NULL, false,
        false, NULL, true, 0),
    (4, 'Наталія', 'Шевчук', 'dispatcher1@test.com', 'DISPATCHER1@TEST.COM', 'dispatcher1@test.com', 'DISPATCHER1@TEST.COM',
        false, 'AQAAAAIAAYagAAAAEI3d4UxHRasW3sCr4bZxTyf71klpkdaA1YzJieFSvTUbBqbGHJT5ZpLjVAiaV9rInw==', 'MRDX4GEFQ32VF7I2W37UMCHGPOZSBRPN', gen_random_uuid()::text, NULL, false,
        false, NULL, true, 0),
    (5, 'Олег', 'Ткаченко', 'dispatcher2@test.com', 'DISPATCHER2@TEST.COM', 'dispatcher2@test.com', 'DISPATCHER2@TEST.COM',
        false, 'AQAAAAIAAYagAAAAEJdoQVEnypOeG7/a61b/6/6zoaOx+LbrnXbDtwb1meA241SsBeohcFZ9P2TcfzAnQQ==', 'CDLERAYBUPTMMHZXNFF37XCG346LBGWL', gen_random_uuid()::text, NULL, false,
        false, NULL, true, 0),
    (6, 'Марина', 'Кравченко', 'dispatcher3@test.com', 'DISPATCHER3@TEST.COM', 'dispatcher3@test.com', 'DISPATCHER3@TEST.COM',
        false, 'AQAAAAIAAYagAAAAEL3yI2ogvOVXKByB2T14xnjPZgG0RaeIdrkm5k08g4YUtQZ+EHHYpwpBLtBOWaPKHA==', 'O374ZZKSYNXBYRXZAKJJVL3D2M7LM7J7', gen_random_uuid()::text, NULL, false,
        false, NULL, true, 0),
    (7, 'Микола', 'Савченко', 'driver1@test.com', 'DRIVER1@TEST.COM', 'driver1@test.com', 'DRIVER1@TEST.COM',
        false, 'AQAAAAIAAYagAAAAELAEE5Yxxe8tXj0T1QvjD6fFOSpXasjit1GRgr0o6/79ym6j1vPtQqMwRntTcCgrWA==', 'TQPMBWP47IHTPDOQCN22LTREXDVN662J', gen_random_uuid()::text, NULL, false,
        false, NULL, true, 0),
    (8, 'Іван', 'Поліщук', 'driver2@test.com', 'DRIVER2@TEST.COM', 'driver2@test.com', 'DRIVER2@TEST.COM',
        false, 'AQAAAAIAAYagAAAAEDkdT5Zy5l+ZqF2zTVkkBjt7m3cUSwRGq36tKoSS52q+6CJ303qlkgX7E7AtKq5I9g==', 'HWERC3JJBUXHPF3EG4H2INIABE2GWQBW', gen_random_uuid()::text, NULL, false,
        false, NULL, true, 0),
    (9, 'Сергій', 'Лисенко', 'driver3@test.com', 'DRIVER3@TEST.COM', 'driver3@test.com', 'DRIVER3@TEST.COM',
        false, 'AQAAAAIAAYagAAAAEKfO3xr62wS52BJgG2KGApUvIi1K7Sfl5sEDBkte9C80bc4qVGqHemwkbPyuoDXVVw==', 'CHPYFZUC7JWKMEIMU5NDLIVR57XUJHCM', gen_random_uuid()::text, NULL, false,
        false, NULL, true, 0),
    (10, 'Тарас', 'Гончаренко', 'driver4@test.com', 'DRIVER4@TEST.COM', 'driver4@test.com', 'DRIVER4@TEST.COM',
        false, 'AQAAAAIAAYagAAAAEKqpQNE5Vi27xikow58fn1YWUhI15QseQdhxb1+B8ROrNjZl/Y4enPEQAqMK1zQCYQ==', 'FLWZ33I3BYBGEC3UUYOUUETNIPQACLZX', gen_random_uuid()::text, NULL, false,
        false, NULL, true, 0),
    (11, 'Василь', 'Руденко', 'driver5@test.com', 'DRIVER5@TEST.COM', 'driver5@test.com', 'DRIVER5@TEST.COM',
        false, 'AQAAAAIAAYagAAAAEJ5NwxNTlUrLto8UzPxZ9hPBmaDwVDGHmaAQe+6KpEF5ZMPARytvEXntORYQeQuLDg==', 'MSVJAI4E6BHFDDURLTZXASDOC6377BOR', gen_random_uuid()::text, NULL, false,
        false, NULL, true, 0),
    (12, 'Анна', 'Литвиненко', 'test1@test.com', 'TEST1@TEST.COM', 'test1@test.com', 'TEST1@TEST.COM',
        false, 'AQAAAAIAAYagAAAAEPzWMZYjlI+InFD1XmdfXjtjZRs+BBLky6s5AnryFKe/MnShKddigSXeLUL2qidlrg==', '4BVH35XVJOB3Q76EISYCQNLRWZUJFCOW', gen_random_uuid()::text, NULL, false,
        false, NULL, true, 0),
    (13, 'Дмитро', 'Мороз', 'test2@test.com', 'TEST2@TEST.COM', 'test2@test.com', 'TEST2@TEST.COM',
        false, 'AQAAAAIAAYagAAAAENRr/ZNbmVVb5c877yTlfUV3s+e6gM9cgTWs0PClo2RGxHzCRQCf5+f0rg63hR0VjA==', 'MFJPCFKHO35P2M5D5QJKIN3UJCH5BUEO', gen_random_uuid()::text, NULL, false,
        false, NULL, true, 0),
    (14, 'Юлія', 'Павленко', 'test3@test.com', 'TEST3@TEST.COM', 'test3@test.com', 'TEST3@TEST.COM',
        false, 'AQAAAAIAAYagAAAAEOTBZTbcaWoB3G8OhEbsHcxH1eixauhTPXm2MMdk6f8auJtUgAPOvMrrhu9UzvJfuQ==', 'FOQKUGI4VDVJOW7H5OM4QG4FM6FWOONW', gen_random_uuid()::text, NULL, false,
        false, NULL, true, 0);

INSERT INTO asp_net_user_roles (user_id, role_id) VALUES
    (1, 1),
    (2, 1),
    (3, 1),
    (4, 2),
    (5, 2),
    (6, 2),
    (7, 3),
    (8, 3),
    (9, 3),
    (10, 3),
    (11, 3),
    (12, 4),
    (13, 4),
    (14, 4);

INSERT INTO vehicles (id, model, license_plate, capacity_kg, mileage, next_maintenance_date) VALUES
    (1, 'Renault Master', 'AA1234KX', 1500, 84210, (now() AT TIME ZONE 'Europe/Kyiv')::date + 20),
    (2, 'Ford Transit', 'AA5678KI', 1200, 132400, (now() AT TIME ZONE 'Europe/Kyiv')::date + 5),
    (3, 'Mercedes-Benz Sprinter', 'KA2045AB', 1800, 61500, (now() AT TIME ZONE 'Europe/Kyiv')::date + 60),
    (4, 'Volkswagen Caddy', 'AI7311HO', 700, 45890, (now() AT TIME ZONE 'Europe/Kyiv')::date + -3),
    (5, 'Peugeot Partner', 'BC4410EP', 600, 158020, NULL),
    (6, 'Iveco Daily', 'AA9902MT', 3500, 210300, (now() AT TIME ZONE 'Europe/Kyiv')::date + 35);

INSERT INTO drivers (id, user_id, license_number, vehicle_id) VALUES
    (1, 7, 'BXA482913', 1),
    (2, 8, 'KXE105377', 2),
    (3, 9, 'AAB774120', 3),
    (4, 10, 'BCM390851', 4),
    (5, 11, 'KAT612048', NULL);

INSERT INTO clients (id, user_id, phone_number) VALUES
    (1, 12, '+380671234567'),
    (2, 13, '+380501112233'),
    (3, 14, '+380931234455');

INSERT INTO deliveries (id, client_id, driver_id, pickup_latitude, pickup_longitude, pickup_address,
    pickup_address_resolved_at, dropoff_latitude, dropoff_longitude, dropoff_address, dropoff_address_resolved_at,
    package_details, package_weight_kg, delivery_notes, window_earliest_at, window_latest_at, status, created_at) VALUES
    (1, 1, 1, 50.4836, 30.5206, '26, вулиця Електриків, Рибальський острів, Подільський район, Київ, 04176, Україна',
        pg_temp.k(-7, '16:20'), 50.4475, 30.5225, '22, вулиця Хрещатик, Печерський район, Київ, 01001, Україна', pg_temp.k(-7, '16:20'),
        'Документи у конверті A4', 0.5, 'Передати на рецепцію, 3 поверх', pg_temp.k(-6, '10:00'), pg_temp.k(-6, '13:00'), 'Delivered', pg_temp.k(-7, '16:20')),
    (2, 2, 2, 50.4836, 30.5206, '26, вулиця Електриків, Рибальський острів, Подільський район, Київ, 04176, Україна',
        pg_temp.k(-7, '18:02'), 50.4547, 30.4466, '40, проспект Перемоги, Шевченківський район, Київ, 03057, Україна', pg_temp.k(-7, '18:02'),
        'Ноутбук у заводській коробці', 3.2, NULL, NULL, NULL, 'Delivered', pg_temp.k(-7, '18:02')),
    (3, 3, 3, 50.4836, 30.5206, '26, вулиця Електриків, Рибальський острів, Подільський район, Київ, 04176, Україна',
        pg_temp.k(-6, '14:40'), 50.4021, 30.6264, '8, проспект Миколи Бажана, Дарницький район, Київ, 02140, Україна', pg_temp.k(-6, '14:40'),
        'Керамічна плитка, 4 коробки', 96, 'Підйом на 5 поверх, ліфт працює', pg_temp.k(-5, '09:00'), pg_temp.k(-5, '12:00'), 'Delivered', pg_temp.k(-6, '14:40')),
    (4, 1, 1, 50.4497, 30.4282, '154, Борщагівська вулиця, Солом''янський район, Київ, 03056, Україна',
        pg_temp.k(-6, '11:05'), 50.4364, 30.4948, '121, вулиця Саксаганського, Шевченківський район, Київ, 01032, Україна', pg_temp.k(-6, '11:05'),
        'Посуд — крихке, не перевертати', 12.5, 'Крихке!', NULL, NULL, 'Delivered', pg_temp.k(-6, '11:05')),
    (5, NULL, 4, 50.453, 30.596, '15, Броварський проспект, Дніпровський район, Київ, 02002, Україна',
        pg_temp.k(-5, '09:30'), 50.511, 30.79, '140, Київська вулиця, Бровари, Броварський район, Київська область, 07400, Україна', pg_temp.k(-5, '09:30'),
        'Офісні стільці, 2 шт. у пакуванні', 28, 'Замовлення по телефону, оплата на місці', NULL, NULL, 'Delivered', pg_temp.k(-5, '09:30')),
    (6, 2, 2, 50.4836, 30.5206, '26, вулиця Електриків, Рибальський острів, Подільський район, Київ, 04176, Україна',
        pg_temp.k(-5, '17:45'), 50.3527, 30.955, '2, вулиця Київський Шлях, Бориспіль, Бориспільський район, Київська область, 08300, Україна', pg_temp.k(-5, '17:45'),
        'Палета з кавою в зернах', 320, 'Потрібен рохля на розвантаженні', pg_temp.k(-4, '08:00'), pg_temp.k(-4, '14:00'), 'Delivered', pg_temp.k(-5, '17:45')),
    (7, 3, 3, 50.5079, 30.4985, '19, Оболонський проспект, Оболонський район, Київ, 04205, Україна',
        pg_temp.k(-4, '15:10'), 50.4269, 30.537, '26, бульвар Лесі Українки, Печерський район, Київ, 01133, Україна', pg_temp.k(-4, '15:10'),
        'Медичні витратні матеріали', 6, 'Зберігати сухим', NULL, NULL, 'Delivered', pg_temp.k(-4, '15:10')),
    (8, 1, 1, 50.4565, 30.4952, '37, вулиця Січових Стрільців, Шевченківський район, Київ, 04053, Україна',
        pg_temp.k(-3, '10:00'), 50.4206, 30.5154, '176, вулиця Антоновича, Голосіївський район, Київ, 03150, Україна', pg_temp.k(-3, '10:00'),
        'Мікрохвильова піч', 14, NULL, pg_temp.k(-2, '12:00'), pg_temp.k(-2, '15:00'), 'Delivered', pg_temp.k(-3, '10:00')),
    (9, 2, 4, 50.4268, 30.5172, '72, Велика Васильківська вулиця, Голосіївський район, Київ, 03150, Україна',
        pg_temp.k(-3, '19:20'), 50.399, 30.531, '30, проспект Науки, Голосіївський район, Київ, 03039, Україна', pg_temp.k(-3, '19:20'),
        'Одяг, 3 пакунки', 4.5, NULL, NULL, NULL, 'Delivered', pg_temp.k(-3, '19:20')),
    (10, 3, 5, 50.4693, 30.4605, '36, вулиця Юрія Іллєнка, Шевченківський район, Київ, 04119, Україна',
        pg_temp.k(-2, '13:00'), 50.5212, 30.2507, '120, Соборна вулиця, Ірпінь, Бучанський район, Київська область, 08200, Україна', pg_temp.k(-2, '13:00'),
        'Запчастини для авто (гальмівні диски)', 22, 'Подзвонити за 30 хв до приїзду', NULL, NULL, 'Delivered', pg_temp.k(-2, '13:00')),
    (11, 1, 2, 50.4836, 30.5206, '26, вулиця Електриків, Рибальський острів, Подільський район, Київ, 04176, Україна',
        pg_temp.k(-2, '16:30'), 50.4097, 30.6624, '175, Харківське шосе, Дарницький район, Київ, 02121, Україна', pg_temp.k(-2, '16:30'),
        'Пральна машина', 65, 'Потрібні двоє вантажників', pg_temp.k(-1, '13:00'), pg_temp.k(-1, '17:00'), 'Delivered', pg_temp.k(-2, '16:30')),
    (12, 2, 3, 50.4836, 30.5206, '26, вулиця Електриків, Рибальський острів, Подільський район, Київ, 04176, Україна',
        pg_temp.k(-3, '11:00'), 50.4497, 30.4282, '154, Борщагівська вулиця, Солом''янський район, Київ, 03056, Україна', pg_temp.k(-3, '11:00'),
        'Квіти та торт', 3, 'Сюрприз — не дзвонити отримувачу заздалегідь', pg_temp.k(-3, '17:00'), pg_temp.k(-3, '19:00'), 'Failed', pg_temp.k(-3, '11:00')),
    (13, 3, 1, 50.4475, 30.5225, '22, вулиця Хрещатик, Печерський район, Київ, 01001, Україна',
        pg_temp.k(-3, '09:00'), 50.5079, 30.4985, '19, Оболонський проспект, Оболонський район, Київ, 04205, Україна', pg_temp.k(-3, '09:00'),
        'Пакет документів для нотаріуса', 0.8, NULL, NULL, NULL, 'Delivered', pg_temp.k(-3, '09:00')),
    (14, 1, 4, 50.4364, 30.4948, '121, вулиця Саксаганського, Шевченківський район, Київ, 01032, Україна',
        pg_temp.k(-2, '15:00'), 49.7988, 30.1153, '30, Олександрійський бульвар, Біла Церква, Білоцерківський район, Київська область, 09100, Україна', pg_temp.k(-2, '15:00'),
        'Канцтовари для офісу, 2 коробки', 18, NULL, NULL, NULL, 'Failed', pg_temp.k(-2, '15:00')),
    (15, 2, 1, 50.4836, 30.5206, '26, вулиця Електриків, Рибальський острів, Подільський район, Київ, 04176, Україна',
        pg_temp.k(-1, '18:40'), 50.4021, 30.6264, '8, проспект Миколи Бажана, Дарницький район, Київ, 02140, Україна', pg_temp.k(-1, '18:40'),
        'Ноутбук і зарядний пристрій', 2.8, NULL, now() + interval '60 minutes', now() + interval '180 minutes', 'InTransit', pg_temp.k(-1, '18:40')),
    (16, 3, 2, 50.4497, 30.4282, '154, Борщагівська вулиця, Солом''янський район, Київ, 03056, Україна',
        pg_temp.k(-1, '12:15'), 50.453, 30.596, '15, Броварський проспект, Дніпровський район, Київ, 02002, Україна', pg_temp.k(-1, '12:15'),
        'Офісні стільці, 3 шт.', 30, NULL, NULL, NULL, 'InTransit', pg_temp.k(-1, '12:15')),
    (17, 1, 3, 50.5079, 30.4985, '19, Оболонський проспект, Оболонський район, Київ, 04205, Україна',
        pg_temp.k(-1, '17:10'), 50.4268, 30.5172, '72, Велика Васильківська вулиця, Голосіївський район, Київ, 03150, Україна', pg_temp.k(-1, '17:10'),
        'Медичні витратні матеріали', 5, 'Код домофону 47К', now() - interval '30 minutes', now() + interval '90 minutes', 'InTransit', pg_temp.k(-1, '17:10')),
    (18, 2, 5, 50.4547, 30.4466, '40, проспект Перемоги, Шевченківський район, Київ, 03057, Україна',
        now() - interval '240 minutes', 50.4565, 30.4952, '37, вулиця Січових Стрільців, Шевченківський район, Київ, 04053, Україна', now() - interval '240 minutes',
        'Одяг, 1 пакунок', 2, NULL, NULL, NULL, 'InTransit', now() - interval '240 minutes'),
    (19, 3, 1, 50.4836, 30.5206, '26, вулиця Електриків, Рибальський острів, Подільський район, Київ, 04176, Україна',
        now() - interval '400 minutes', 50.4269, 30.537, '26, бульвар Лесі Українки, Печерський район, Київ, 01133, Україна', now() - interval '400 minutes',
        'Договори в конверті', 0.3, NULL, NULL, NULL, 'Delivered', now() - interval '400 minutes'),
    (20, 1, 2, 50.4836, 30.5206, '26, вулиця Електриків, Рибальський острів, Подільський район, Київ, 04176, Україна',
        now() - interval '180 minutes', 50.511, 30.79, '140, Київська вулиця, Бровари, Броварський район, Київська область, 07400, Україна', now() - interval '180 minutes',
        'Посуд — набір тарілок, крихке', 9, 'Крихке!', pg_temp.k(1, '10:00'), pg_temp.k(1, '13:00'), 'Pending', now() - interval '180 minutes'),
    (21, 2, 3, 50.4206, 30.5154, '176, вулиця Антоновича, Голосіївський район, Київ, 03150, Україна',
        now() - interval '150 minutes', 50.4693, 30.4605, '36, вулиця Юрія Іллєнка, Шевченківський район, Київ, 04119, Україна', now() - interval '150 minutes',
        'Керамічна плитка, 6 коробок', 140, NULL, pg_temp.k(1, '09:00'), pg_temp.k(1, '12:00'), 'Pending', now() - interval '150 minutes'),
    (22, 3, 4, 50.4097, 30.6624, '175, Харківське шосе, Дарницький район, Київ, 02121, Україна',
        now() - interval '200 minutes', 50.4475, 30.5225, '22, вулиця Хрещатик, Печерський район, Київ, 01001, Україна', now() - interval '200 minutes',
        'Мікрохвильова піч', 13, NULL, now() + interval '120 minutes', now() + interval '300 minutes', 'Pending', now() - interval '200 minutes'),
    (23, 1, NULL, 50.4836, 30.5206, '26, вулиця Електриків, Рибальський острів, Подільський район, Київ, 04176, Україна',
        now() - interval '95 minutes', 50.399, 30.531, '30, проспект Науки, Голосіївський район, Київ, 03039, Україна', now() - interval '95 minutes',
        'Запчастини для авто (амортизатори)', 45, NULL, pg_temp.k(1, '14:00'), pg_temp.k(1, '18:00'), 'Pending', now() - interval '95 minutes'),
    (24, 2, NULL, 50.4268, 30.5172, '72, Велика Васильківська вулиця, Голосіївський район, Київ, 03150, Україна',
        now() - interval '60 minutes', 50.5212, 30.2507, '120, Соборна вулиця, Ірпінь, Бучанський район, Київська область, 08200, Україна', now() - interval '60 minutes',
        'Кава в зернах, 8 мішків', 80, 'Розвантаження з тильного входу', NULL, NULL, 'Pending', now() - interval '60 minutes'),
    (25, 3, NULL, 50.4565, 30.4952, '37, вулиця Січових Стрільців, Шевченківський район, Київ, 04053, Україна',
        now() - interval '25 minutes', 50.4547, 30.4466, '40, проспект Перемоги, Шевченківський район, Київ, 03057, Україна', now() - interval '25 minutes',
        'Квіти', 2, 'Букет — тримати вертикально', now() + interval '240 minutes', now() + interval '360 minutes', 'Pending', now() - interval '25 minutes'),
    (26, NULL, NULL, 50.453, 30.596, '15, Броварський проспект, Дніпровський район, Київ, 02002, Україна',
        now() - interval '10 minutes', 50.3527, 30.955, '2, вулиця Київський Шлях, Бориспіль, Бориспільський район, Київська область, 08300, Україна', now() - interval '10 minutes',
        'Канцтовари, 3 коробки', 25, 'Замовлення по телефону', NULL, NULL, 'Pending', now() - interval '10 minutes');

INSERT INTO timeline_entries (delivery_id, actor_user_id, actor_display_name, actor_role, previous_status,
    new_status, note, occurred_at) VALUES
    (1, 7, 'Микола Савченко', 'Driver', 'Pending', 'InTransit', NULL, pg_temp.k(-6, '10:05')),
    (1, 7, 'Микола Савченко', 'Driver', 'InTransit', 'Delivered', 'Вручено особисто, отримувач розписався в паперовій накладній.', pg_temp.k(-6, '10:50')),
    (2, 8, 'Іван Поліщук', 'Driver', 'Pending', 'InTransit', NULL, pg_temp.k(-6, '11:15')),
    (2, 8, 'Іван Поліщук', 'Driver', 'InTransit', 'Delivered', 'Вручено особисто, отримувач розписався в паперовій накладній.', pg_temp.k(-6, '12:05')),
    (3, 9, 'Сергій Лисенко', 'Driver', 'Pending', 'InTransit', NULL, pg_temp.k(-5, '09:20')),
    (3, 9, 'Сергій Лисенко', 'Driver', 'InTransit', 'Delivered', 'Вручено особисто, отримувач розписався в паперовій накладній.', pg_temp.k(-5, '10:35')),
    (4, 7, 'Микола Савченко', 'Driver', 'Pending', 'InTransit', NULL, pg_temp.k(-5, '13:10')),
    (4, 7, 'Микола Савченко', 'Driver', 'InTransit', 'Delivered', 'Вручено особисто, отримувач розписався в паперовій накладній.', pg_temp.k(-5, '14:00')),
    (5, 10, 'Тарас Гончаренко', 'Driver', 'Pending', 'InTransit', NULL, pg_temp.k(-4, '10:00')),
    (5, 10, 'Тарас Гончаренко', 'Driver', 'InTransit', 'Delivered', 'Вручено особисто, отримувач розписався в паперовій накладній.', pg_temp.k(-4, '11:20')),
    (6, 8, 'Іван Поліщук', 'Driver', 'Pending', 'InTransit', NULL, pg_temp.k(-4, '08:30')),
    (6, 8, 'Іван Поліщук', 'Driver', 'InTransit', 'Delivered', 'Вручено особисто, отримувач розписався в паперовій накладній.', pg_temp.k(-4, '10:15')),
    (7, 9, 'Сергій Лисенко', 'Driver', 'Pending', 'InTransit', NULL, pg_temp.k(-3, '09:40')),
    (7, 9, 'Сергій Лисенко', 'Driver', 'InTransit', 'Delivered', 'Вручено особисто, отримувач розписався в паперовій накладній.', pg_temp.k(-3, '10:30')),
    (8, 7, 'Микола Савченко', 'Driver', 'Pending', 'InTransit', NULL, pg_temp.k(-2, '12:10')),
    (8, 7, 'Микола Савченко', 'Driver', NULL, NULL, 'Затримка через ремонт дороги на Антоновича.', pg_temp.k(-2, '14:20')),
    (8, 7, 'Микола Савченко', 'Driver', 'InTransit', 'Delivered', 'Вручено особисто, отримувач розписався в паперовій накладній.', pg_temp.k(-2, '15:40')),
    (9, 10, 'Тарас Гончаренко', 'Driver', 'Pending', 'InTransit', NULL, pg_temp.k(-2, '10:30')),
    (9, 10, 'Тарас Гончаренко', 'Driver', 'InTransit', 'Delivered', 'Вручено особисто, отримувач розписався в паперовій накладній.', pg_temp.k(-2, '11:15')),
    (10, 11, 'Василь Руденко', 'Driver', 'Pending', 'InTransit', NULL, pg_temp.k(-1, '09:15')),
    (10, 11, 'Василь Руденко', 'Driver', 'InTransit', 'Delivered', 'Вручено особисто, отримувач розписався в паперовій накладній.', pg_temp.k(-1, '10:40')),
    (11, 8, 'Іван Поліщук', 'Driver', 'Pending', 'InTransit', NULL, pg_temp.k(-1, '13:20')),
    (11, 8, 'Іван Поліщук', 'Driver', 'InTransit', 'Delivered', 'Вручено особисто, отримувач розписався в паперовій накладній.', pg_temp.k(-1, '14:30')),
    (12, 9, 'Сергій Лисенко', 'Driver', 'Pending', 'InTransit', NULL, pg_temp.k(-3, '17:05')),
    (12, 9, 'Сергій Лисенко', 'Driver', 'InTransit', 'Failed', 'Отримувача немає вдома, телефон поза зоною досяжності.', pg_temp.k(-3, '18:30')),
    (13, 7, 'Микола Савченко', 'Driver', 'Pending', 'InTransit', NULL, pg_temp.k(-2, '09:30')),
    (13, 7, 'Микола Савченко', 'Driver', 'InTransit', 'Failed', 'Офіс зачинено, на дверях оголошення про переїзд.', pg_temp.k(-2, '10:15')),
    (13, 4, 'Наталія Шевчук', 'Dispatcher', NULL, NULL, 'Клієнт підтвердив нову дату — завтра зранку.', pg_temp.k(-2, '11:00')),
    (13, 4, 'Наталія Шевчук', 'Dispatcher', 'Failed', 'InTransit', NULL, pg_temp.k(-1, '09:05')),
    (13, 7, 'Микола Савченко', 'Driver', 'InTransit', 'Delivered', 'Вручено особисто, отримувач розписався в паперовій накладній.', pg_temp.k(-1, '09:50')),
    (14, 10, 'Тарас Гончаренко', 'Driver', 'Pending', 'InTransit', NULL, pg_temp.k(-1, '11:00')),
    (14, 10, 'Тарас Гончаренко', 'Driver', 'InTransit', 'Failed', 'Склад отримувача не приймає без попереднього запису.', pg_temp.k(-1, '13:20')),
    (15, 7, 'Микола Савченко', 'Driver', 'Pending', 'InTransit', NULL, now() - interval '40 minutes'),
    (16, 8, 'Іван Поліщук', 'Driver', 'Pending', 'InTransit', NULL, now() - interval '75 minutes'),
    (17, 5, 'Олег Ткаченко', 'Dispatcher', 'Pending', 'InTransit', NULL, now() - interval '90 minutes'),
    (17, 9, 'Сергій Лисенко', 'Driver', NULL, NULL, 'Затор на Північному мосту, запізнююсь приблизно на 15 хв.', now() - interval '20 minutes'),
    (18, 11, 'Василь Руденко', 'Driver', 'Pending', 'InTransit', NULL, now() - interval '50 minutes'),
    (19, 7, 'Микола Савченко', 'Driver', 'Pending', 'InTransit', NULL, now() - interval '300 minutes'),
    (19, 7, 'Микола Савченко', 'Driver', 'InTransit', 'Delivered', 'Вручено особисто, отримувач розписався в паперовій накладній.', now() - interval '250 minutes');

-- One status-change email per status change on a delivery that has a client, as the app sends.
INSERT INTO notification_attempts (delivery_id, kind, recipient, attempted_at, outcome, error)
SELECT t.delivery_id, 'StatusChange', u.email, t.occurred_at + interval '2 seconds', 'Sent', NULL
FROM timeline_entries t
JOIN deliveries d ON d.id = t.delivery_id
JOIN clients c ON c.id = d.client_id
JOIN asp_net_users u ON u.id = c.user_id
WHERE t.new_status IS NOT NULL
ORDER BY t.occurred_at;

INSERT INTO reviews (delivery_id, client_id, rating, text, created_at) VALUES
    (1, 1, 5, 'Привезли швидше, ніж обіцяли. Дякую!', pg_temp.k(-6, '12:30')),
    (4, 1, 4, 'Все ціле, але кур''єр не попередив про приїзд.', pg_temp.k(-5, '18:00')),
    (6, 2, 3, 'Доставили, але без рохлі — розвантажували вручну.', pg_temp.k(-4, '16:00')),
    (7, 3, 5, 'Акуратно і вчасно, рекомендую.', pg_temp.k(-3, '13:10')),
    (8, 1, 2, 'Запізнення на 40 хвилин без попередження.', pg_temp.k(-2, '19:00')),
    (11, 1, 5, 'Двоє вантажників, усе підняли на поверх. Супер.', pg_temp.k(-1, '17:45')),
    (13, 3, 4, 'Перша спроба не вдалася, але наступного дня все вирішили.', pg_temp.k(-1, '12:00'));

INSERT INTO messages (driver_id, sender_user_id, text, sent_at) VALUES
    (1, 4, 'Миколо, доброго ранку! На сьогодні у вас доставка на Бажана, ноутбук.', now() - interval '70 minutes'),
    (1, 7, 'Доброго ранку, бачу. Виїжджаю зі складу.', now() - interval '45 minutes'),
    (1, 4, 'Клієнт просив передзвонити за 10 хвилин до приїзду.', now() - interval '35 minutes'),
    (1, 7, 'Добре, зроблю.', now() - interval '33 minutes'),
    (2, 8, 'Стільці забрав, їду на Броварський.', now() - interval '70 minutes'),
    (2, 5, 'Прийнято, дякую.', now() - interval '68 minutes'),
    (3, 9, 'На Північному мосту затор, буду пізніше на 15 хв.', now() - interval '22 minutes'),
    (3, 5, 'Дякую, попереджу клієнта.', now() - interval '18 minutes'),
    (4, 4, 'Тарасе, нагадую: у Caddy прострочене ТО, заїдьте на сервіс цього тижня.', pg_temp.k(-1, '17:30')),
    (4, 10, 'Зрозумів, запишуся на четвер.', pg_temp.k(-1, '17:42')),
    (5, 11, 'Доброго дня, мені ще не закріпили авто. Їжджу на своєму?', pg_temp.k(-1, '08:40')),
    (5, 6, 'Так, поки що на своєму, легкі замовлення. Авто буде наступного тижня.', pg_temp.k(-1, '08:55'));

INSERT INTO shifts (driver_id, started_at, ended_at) VALUES
    (1, pg_temp.k(-5, '08:00'), pg_temp.k(-5, '17:00')),
    (1, pg_temp.k(-4, '08:00'), pg_temp.k(-4, '17:00')),
    (1, pg_temp.k(-3, '08:00'), pg_temp.k(-3, '17:00')),
    (1, pg_temp.k(-2, '08:00'), pg_temp.k(-2, '17:00')),
    (2, pg_temp.k(-6, '08:30'), pg_temp.k(-6, '18:00')),
    (2, pg_temp.k(-5, '08:30'), pg_temp.k(-5, '18:00')),
    (2, pg_temp.k(-4, '08:30'), pg_temp.k(-4, '18:00')),
    (2, pg_temp.k(-3, '08:30'), pg_temp.k(-3, '18:00')),
    (2, pg_temp.k(-1, '08:30'), pg_temp.k(-1, '18:00')),
    (3, pg_temp.k(-6, '08:00'), pg_temp.k(-6, '17:00')),
    (3, pg_temp.k(-5, '08:00'), pg_temp.k(-5, '17:00')),
    (3, pg_temp.k(-4, '08:00'), pg_temp.k(-4, '17:00')),
    (3, pg_temp.k(-2, '08:00'), pg_temp.k(-2, '17:00')),
    (3, pg_temp.k(-1, '08:00'), pg_temp.k(-1, '17:00')),
    (4, pg_temp.k(-6, '08:30'), pg_temp.k(-6, '18:00')),
    (4, pg_temp.k(-5, '08:30'), pg_temp.k(-5, '18:00')),
    (4, pg_temp.k(-3, '08:30'), pg_temp.k(-3, '18:00')),
    (4, pg_temp.k(-2, '08:30'), pg_temp.k(-2, '18:00')),
    (4, pg_temp.k(-1, '08:30'), pg_temp.k(-1, '18:00')),
    (5, pg_temp.k(-6, '08:00'), pg_temp.k(-6, '17:00')),
    (5, pg_temp.k(-4, '08:00'), pg_temp.k(-4, '17:00')),
    (5, pg_temp.k(-3, '08:00'), pg_temp.k(-3, '17:00')),
    (5, pg_temp.k(-2, '08:00'), pg_temp.k(-2, '17:00')),
    (5, pg_temp.k(-1, '08:00'), pg_temp.k(-1, '17:00')),
    (1, now() - interval '187 minutes', NULL),
    (2, now() - interval '194 minutes', NULL),
    (3, now() - interval '201 minutes', NULL),
    (5, now() - interval '215 minutes', NULL),
    (4, now() - interval '420 minutes', now() - interval '120 minutes');

-- Explicit ids above: move every identity past them.
SELECT setval(pg_get_serial_sequence('asp_net_roles', 'id'), coalesce(max(id), 0) + 1, false) FROM asp_net_roles;
SELECT setval(pg_get_serial_sequence('asp_net_users', 'id'), coalesce(max(id), 0) + 1, false) FROM asp_net_users;
SELECT setval(pg_get_serial_sequence('vehicles', 'id'), coalesce(max(id), 0) + 1, false) FROM vehicles;
SELECT setval(pg_get_serial_sequence('drivers', 'id'), coalesce(max(id), 0) + 1, false) FROM drivers;
SELECT setval(pg_get_serial_sequence('clients', 'id'), coalesce(max(id), 0) + 1, false) FROM clients;
SELECT setval(pg_get_serial_sequence('deliveries', 'id'), coalesce(max(id), 0) + 1, false) FROM deliveries;
SELECT setval(pg_get_serial_sequence('timeline_entries', 'id'), coalesce(max(id), 0) + 1, false) FROM timeline_entries;
SELECT setval(pg_get_serial_sequence('notification_attempts', 'id'), coalesce(max(id), 0) + 1, false) FROM notification_attempts;
SELECT setval(pg_get_serial_sequence('reviews', 'id'), coalesce(max(id), 0) + 1, false) FROM reviews;
SELECT setval(pg_get_serial_sequence('messages', 'id'), coalesce(max(id), 0) + 1, false) FROM messages;
SELECT setval(pg_get_serial_sequence('shifts', 'id'), coalesce(max(id), 0) + 1, false) FROM shifts;
SELECT setval(pg_get_serial_sequence('proof_of_deliveries', 'id'), coalesce(max(id), 0) + 1, false) FROM proof_of_deliveries;
SELECT setval(pg_get_serial_sequence('proof_assets', 'id'), coalesce(max(id), 0) + 1, false) FROM proof_assets;
SELECT setval(pg_get_serial_sequence('asp_net_role_claims', 'id'), coalesce(max(id), 0) + 1, false) FROM asp_net_role_claims;
SELECT setval(pg_get_serial_sequence('asp_net_user_claims', 'id'), coalesce(max(id), 0) + 1, false) FROM asp_net_user_claims;

COMMIT;
