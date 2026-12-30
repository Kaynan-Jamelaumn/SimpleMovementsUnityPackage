--
-- PostgreSQL database dump
--



SET statement_timeout = 0;
SET lock_timeout = 0;
SET idle_in_transaction_session_timeout = 0;
SET client_encoding = 'UTF8';
SET standard_conforming_strings = on;
SELECT pg_catalog.set_config('search_path', '', false);
SET check_function_bodies = false;
SET xmloption = content;
SET client_min_messages = warning;
SET row_security = off;

SET default_tablespace = '';

SET default_table_access_method = heap;

--
-- Name: sm_accounts; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.sm_accounts (
    id text NOT NULL,
    name text NOT NULL,
    name_key text NOT NULL,
    password_hash text NOT NULL,
    created_ms bigint NOT NULL,
    last_login_ms bigint DEFAULT 0 NOT NULL,
    banned integer DEFAULT 0 NOT NULL,
    ban_reason text DEFAULT ''::text NOT NULL
);


--
-- Name: sm_audit; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.sm_audit (
    id bigint NOT NULL,
    at_ms bigint NOT NULL,
    kind text NOT NULL,
    character_id text DEFAULT ''::text NOT NULL,
    account_id text DEFAULT ''::text NOT NULL,
    server_id text DEFAULT ''::text NOT NULL,
    detail text DEFAULT ''::text NOT NULL
);


--
-- Name: sm_audit_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.sm_audit_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: sm_audit_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.sm_audit_id_seq OWNED BY public.sm_audit.id;


--
-- Name: sm_character_sections; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.sm_character_sections (
    character_id text NOT NULL,
    name text NOT NULL,
    data text NOT NULL,
    version bigint NOT NULL
);


--
-- Name: sm_characters; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.sm_characters (
    id text NOT NULL,
    account_id text NOT NULL,
    name text NOT NULL,
    name_key text NOT NULL,
    created_ms bigint NOT NULL,
    last_played_ms bigint NOT NULL,
    deleted_ms bigint DEFAULT 0 NOT NULL,
    version bigint NOT NULL,
    epoch bigint DEFAULT 0 NOT NULL,
    last_nonce text DEFAULT ''::text NOT NULL,
    last_transfer_id text DEFAULT ''::text NOT NULL,
    lease_server text DEFAULT ''::text NOT NULL,
    lease_generation bigint DEFAULT 0 NOT NULL,
    lease_realm text DEFAULT ''::text NOT NULL,
    lease_state integer DEFAULT 0 NOT NULL,
    lease_expires_ms bigint DEFAULT 0 NOT NULL,
    xfer_id text DEFAULT ''::text NOT NULL,
    xfer_from_server text DEFAULT ''::text NOT NULL,
    xfer_from_generation bigint DEFAULT 0 NOT NULL,
    xfer_from_realm text DEFAULT ''::text NOT NULL,
    xfer_to_server text DEFAULT ''::text NOT NULL,
    xfer_to_realm text DEFAULT ''::text NOT NULL,
    xfer_created_ms bigint DEFAULT 0 NOT NULL,
    xfer_expires_ms bigint DEFAULT 0 NOT NULL,
    xfer_version bigint DEFAULT 0 NOT NULL
);


--
-- Name: sm_hosts; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.sm_hosts (
    server_id text NOT NULL,
    generation bigint NOT NULL,
    started_ms bigint NOT NULL
);


--
-- Name: sm_meta; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.sm_meta (
    key text NOT NULL,
    value text NOT NULL
);


--
-- Name: sm_audit id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.sm_audit ALTER COLUMN id SET DEFAULT nextval('public.sm_audit_id_seq'::regclass);


--
-- Data for Name: sm_accounts; Type: TABLE DATA; Schema: public; Owner: -
--

INSERT INTO public.sm_accounts (id, name, name_key, password_hash, created_ms, last_login_ms, banned, ban_reason) VALUES ('ece676db15ca4e248023443797c72f9f', 'bob', 'bob', 'pbkdf2-sha256$120000$TKypsQ7yQoHcYn6evgunRA==$XUaqxETK1yJbgNl49j+S1PC93cu6F6Qg+ZT5zuUvvc4=', 1800000000010, 0, 0, '');
INSERT INTO public.sm_accounts (id, name, name_key, password_hash, created_ms, last_login_ms, banned, ban_reason) VALUES ('154104c622ef41528c53448beda8e674', 'dave', 'dave', 'pbkdf2-sha256$120000$YnRkQ1tnZSDpuAMUAms00Q==$lOcXAQebHJ1LuHE71KaaIIj3pSFjvRmeWGWh9kOgOO4=', 1800000000010, 0, 0, '');
INSERT INTO public.sm_accounts (id, name, name_key, password_hash, created_ms, last_login_ms, banned, ban_reason) VALUES ('129925bf686d4cd08e214e5655514af9', 'carol', 'carol', 'pbkdf2-sha256$120000$C4vQRZSKi7jtzrdjazxPKg==$/Zz2QP48pNPpXO7M8OpOCvmbGTkHtbbPLq/ZDmN7kA8=', 1800000000010, 1800000000950, 1, 'cheating');
INSERT INTO public.sm_accounts (id, name, name_key, password_hash, created_ms, last_login_ms, banned, ban_reason) VALUES ('4607cf8dbb1c4a78b5423b6a400b44b2', 'alice', 'alice', 'pbkdf2-sha256$120000$wwWcnYcinCp+39UXykwr9Q==$tEn7kinhxSVwXOUkg6RKVZfj4YBAaPa2OcwsMLG7sIs=', 1800000000010, 1800000000960, 0, '');


--
-- Data for Name: sm_audit; Type: TABLE DATA; Schema: public; Owner: -
--

INSERT INTO public.sm_audit (id, at_ms, kind, character_id, account_id, server_id, detail) VALUES (1, 1800000000000, 'host.registered', '', '', 'city-1', 'generation 1');
INSERT INTO public.sm_audit (id, at_ms, kind, character_id, account_id, server_id, detail) VALUES (2, 1800000000001, 'host.registered', '', '', 'dungeon-1', 'generation 1');
INSERT INTO public.sm_audit (id, at_ms, kind, character_id, account_id, server_id, detail) VALUES (3, 1800000000010, 'account.created', '', '4607cf8dbb1c4a78b5423b6a400b44b2', '', 'alice');
INSERT INTO public.sm_audit (id, at_ms, kind, character_id, account_id, server_id, detail) VALUES (4, 1800000000010, 'account.created', '', 'ece676db15ca4e248023443797c72f9f', '', 'bob');
INSERT INTO public.sm_audit (id, at_ms, kind, character_id, account_id, server_id, detail) VALUES (5, 1800000000010, 'account.created', '', '129925bf686d4cd08e214e5655514af9', '', 'carol');
INSERT INTO public.sm_audit (id, at_ms, kind, character_id, account_id, server_id, detail) VALUES (6, 1800000000010, 'account.created', '', '154104c622ef41528c53448beda8e674', '', 'dave');
INSERT INTO public.sm_audit (id, at_ms, kind, character_id, account_id, server_id, detail) VALUES (7, 1800000000020, 'character.created', 'd90bdab244c74d6db982925ec3ae8c0f', '4607cf8dbb1c4a78b5423b6a400b44b2', '', 'Aria');
INSERT INTO public.sm_audit (id, at_ms, kind, character_id, account_id, server_id, detail) VALUES (8, 1800000000021, 'character.created', '5a6b66d587cc4fa49fac332878d92ae6', '4607cf8dbb1c4a78b5423b6a400b44b2', '', 'Zoë O''Neil');
INSERT INTO public.sm_audit (id, at_ms, kind, character_id, account_id, server_id, detail) VALUES (9, 1800000000022, 'character.created', '02d360c842aa4785a1aa8dd81466d30c', '4607cf8dbb1c4a78b5423b6a400b44b2', '', 'Old Hero');
INSERT INTO public.sm_audit (id, at_ms, kind, character_id, account_id, server_id, detail) VALUES (10, 1800000000023, 'character.created', '8b49f77d647944c095538ee27705de04', '4607cf8dbb1c4a78b5423b6a400b44b2', '', 'Maria');
INSERT INTO public.sm_audit (id, at_ms, kind, character_id, account_id, server_id, detail) VALUES (11, 1800000000024, 'character.created', '5b3a1f0224664c518c7482b9c9fb35bb', '4607cf8dbb1c4a78b5423b6a400b44b2', '', 'Bill');
INSERT INTO public.sm_audit (id, at_ms, kind, character_id, account_id, server_id, detail) VALUES (12, 1800000000025, 'character.created', '1b3a8710f69b4b54ad447873b19ee370', '4607cf8dbb1c4a78b5423b6a400b44b2', '', 'Cleo');
INSERT INTO public.sm_audit (id, at_ms, kind, character_id, account_id, server_id, detail) VALUES (13, 1800000000026, 'character.created', '36ebe2a75f754d7c8728799bc72bd96f', '4607cf8dbb1c4a78b5423b6a400b44b2', '', 'Void Walker');
INSERT INTO public.sm_audit (id, at_ms, kind, character_id, account_id, server_id, detail) VALUES (14, 1800000000027, 'character.created', '252f2428eb1042e8970c07622c198330', 'ece676db15ca4e248023443797c72f9f', '', 'Bryn');
INSERT INTO public.sm_audit (id, at_ms, kind, character_id, account_id, server_id, detail) VALUES (15, 1800000000028, 'character.created', 'ddc47b06fd9f456bbb608d868d3efc47', 'ece676db15ca4e248023443797c72f9f', '', 'Mаria');
INSERT INTO public.sm_audit (id, at_ms, kind, character_id, account_id, server_id, detail) VALUES (16, 1800000000029, 'character.created', 'e198b0702d5c4b9e8288857db22eaf8e', 'ece676db15ca4e248023443797c72f9f', '', 'Bi1l');
INSERT INTO public.sm_audit (id, at_ms, kind, character_id, account_id, server_id, detail) VALUES (17, 1800000000030, 'character.created', 'c397380a8a52416da9fedeee77f89df4', '129925bf686d4cd08e214e5655514af9', '', 'Cato');
INSERT INTO public.sm_audit (id, at_ms, kind, character_id, account_id, server_id, detail) VALUES (18, 1800000000100, 'lease.granted', 'd90bdab244c74d6db982925ec3ae8c0f', '4607cf8dbb1c4a78b5423b6a400b44b2', 'city-1', 'city-1#1/city epoch 1');
INSERT INTO public.sm_audit (id, at_ms, kind, character_id, account_id, server_id, detail) VALUES (19, 1800000000200, 'lease.granted', '5a6b66d587cc4fa49fac332878d92ae6', '4607cf8dbb1c4a78b5423b6a400b44b2', 'city-1', 'city-1#1/city epoch 1');
INSERT INTO public.sm_audit (id, at_ms, kind, character_id, account_id, server_id, detail) VALUES (20, 1800000000220, 'lease.released', '5a6b66d587cc4fa49fac332878d92ae6', '4607cf8dbb1c4a78b5423b6a400b44b2', 'city-1', 'city-1#1/city epoch 1');
INSERT INTO public.sm_audit (id, at_ms, kind, character_id, account_id, server_id, detail) VALUES (21, 1800000000300, 'character.deleted', '02d360c842aa4785a1aa8dd81466d30c', '4607cf8dbb1c4a78b5423b6a400b44b2', '', 'Old Hero');
INSERT INTO public.sm_audit (id, at_ms, kind, character_id, account_id, server_id, detail) VALUES (22, 1800000000400, 'lease.granted', '252f2428eb1042e8970c07622c198330', 'ece676db15ca4e248023443797c72f9f', 'city-1', 'city-1#1/city epoch 1');
INSERT INTO public.sm_audit (id, at_ms, kind, character_id, account_id, server_id, detail) VALUES (23, 1800000000450, 'transfer.begun', '252f2428eb1042e8970c07622c198330', 'ece676db15ca4e248023443797c72f9f', 'city-1', 'cf205bbb3a25423f839cc3f1b07d77d9 city-1#1/city -> dungeon-1/dungeon:7 at v3');
INSERT INTO public.sm_audit (id, at_ms, kind, character_id, account_id, server_id, detail) VALUES (24, 1800000000600, 'lease.granted', '36ebe2a75f754d7c8728799bc72bd96f', '4607cf8dbb1c4a78b5423b6a400b44b2', 'dungeon-1', 'dungeon-1#1/dungeon:3 epoch 1');
INSERT INTO public.sm_audit (id, at_ms, kind, character_id, account_id, server_id, detail) VALUES (25, 1800000000700, 'host.registered', '', '', 'dungeon-1', 'generation 2');
INSERT INTO public.sm_audit (id, at_ms, kind, character_id, account_id, server_id, detail) VALUES (26, 1800000000800, 'lease.granted', '1b3a8710f69b4b54ad447873b19ee370', '4607cf8dbb1c4a78b5423b6a400b44b2', 'city-1', 'city-1#1/city epoch 1');
INSERT INTO public.sm_audit (id, at_ms, kind, character_id, account_id, server_id, detail) VALUES (27, 1800000000850, 'transfer.begun', '1b3a8710f69b4b54ad447873b19ee370', '4607cf8dbb1c4a78b5423b6a400b44b2', 'city-1', '9863dc7399a44c7c90c205feb9cc3d3f city-1#1/city -> dungeon-1/dungeon:9 at v2');
INSERT INTO public.sm_audit (id, at_ms, kind, character_id, account_id, server_id, detail) VALUES (28, 1800000000900, 'transfer.accepted', '1b3a8710f69b4b54ad447873b19ee370', '4607cf8dbb1c4a78b5423b6a400b44b2', 'dungeon-1', '9863dc7399a44c7c90c205feb9cc3d3f -> dungeon-1#2/dungeon:9 epoch 2');
INSERT INTO public.sm_audit (id, at_ms, kind, character_id, account_id, server_id, detail) VALUES (29, 1800000001000, 'fixture.note', '', '', 'city-1', 'generated by the Stage 1 code');


--
-- Data for Name: sm_character_sections; Type: TABLE DATA; Schema: public; Owner: -
--

INSERT INTO public.sm_character_sections (character_id, name, data, version) VALUES ('d90bdab244c74d6db982925ec3ae8c0f', 'card', 'Elf - Ranger - Lv 7', 1);
INSERT INTO public.sm_character_sections (character_id, name, data, version) VALUES ('d90bdab244c74d6db982925ec3ae8c0f', 'profile', '{"name":"aria","race":"elf","class":"ranger","look":{"hair":7}}', 1);
INSERT INTO public.sm_character_sections (character_id, name, data, version) VALUES ('d90bdab244c74d6db982925ec3ae8c0f', 'knowledge', '{"crafting":["forge"],"alchemy":7}', 1);
INSERT INTO public.sm_character_sections (character_id, name, data, version) VALUES ('5a6b66d587cc4fa49fac332878d92ae6', 'card', 'Elf - Ranger - Lv 3', 1);
INSERT INTO public.sm_character_sections (character_id, name, data, version) VALUES ('5a6b66d587cc4fa49fac332878d92ae6', 'profile', '{"name":"zoe","race":"elf","class":"ranger","look":{"hair":3}}', 1);
INSERT INTO public.sm_character_sections (character_id, name, data, version) VALUES ('5a6b66d587cc4fa49fac332878d92ae6', 'inventory', '{"slots":[{"id":"sword","n":1},{"id":"potion","n":3}],"owner":"zoe"}', 1);
INSERT INTO public.sm_character_sections (character_id, name, data, version) VALUES ('5a6b66d587cc4fa49fac332878d92ae6', 'knowledge', '{"crafting":["forge"],"alchemy":3}', 1);
INSERT INTO public.sm_character_sections (character_id, name, data, version) VALUES ('02d360c842aa4785a1aa8dd81466d30c', 'card', 'Elf - Ranger - Lv 9', 1);
INSERT INTO public.sm_character_sections (character_id, name, data, version) VALUES ('02d360c842aa4785a1aa8dd81466d30c', 'profile', '{"name":"oldhero","race":"elf","class":"ranger","look":{"hair":9}}', 1);
INSERT INTO public.sm_character_sections (character_id, name, data, version) VALUES ('02d360c842aa4785a1aa8dd81466d30c', 'inventory', '{"slots":[{"id":"sword","n":1},{"id":"potion","n":9}],"owner":"oldhero"}', 1);
INSERT INTO public.sm_character_sections (character_id, name, data, version) VALUES ('02d360c842aa4785a1aa8dd81466d30c', 'wallet', '{"gold":900,"silver":9}', 1);
INSERT INTO public.sm_character_sections (character_id, name, data, version) VALUES ('02d360c842aa4785a1aa8dd81466d30c', 'location', '{"realm":"city","x":9,"y":2,"z":3}', 1);
INSERT INTO public.sm_character_sections (character_id, name, data, version) VALUES ('02d360c842aa4785a1aa8dd81466d30c', 'knowledge', '{"crafting":["forge"],"alchemy":9}', 1);
INSERT INTO public.sm_character_sections (character_id, name, data, version) VALUES ('8b49f77d647944c095538ee27705de04', 'card', 'Elf - Ranger - Lv 4', 1);
INSERT INTO public.sm_character_sections (character_id, name, data, version) VALUES ('8b49f77d647944c095538ee27705de04', 'profile', '{"name":"maria","race":"elf","class":"ranger","look":{"hair":4}}', 1);
INSERT INTO public.sm_character_sections (character_id, name, data, version) VALUES ('8b49f77d647944c095538ee27705de04', 'inventory', '{"slots":[{"id":"sword","n":1},{"id":"potion","n":4}],"owner":"maria"}', 1);
INSERT INTO public.sm_character_sections (character_id, name, data, version) VALUES ('8b49f77d647944c095538ee27705de04', 'wallet', '{"gold":400,"silver":4}', 1);
INSERT INTO public.sm_character_sections (character_id, name, data, version) VALUES ('8b49f77d647944c095538ee27705de04', 'location', '{"realm":"city","x":4,"y":2,"z":3}', 1);
INSERT INTO public.sm_character_sections (character_id, name, data, version) VALUES ('8b49f77d647944c095538ee27705de04', 'knowledge', '{"crafting":["forge"],"alchemy":4}', 1);
INSERT INTO public.sm_character_sections (character_id, name, data, version) VALUES ('5b3a1f0224664c518c7482b9c9fb35bb', 'card', 'Elf - Ranger - Lv 5', 1);
INSERT INTO public.sm_character_sections (character_id, name, data, version) VALUES ('5b3a1f0224664c518c7482b9c9fb35bb', 'profile', '{"name":"bill","race":"elf","class":"ranger","look":{"hair":5}}', 1);
INSERT INTO public.sm_character_sections (character_id, name, data, version) VALUES ('5b3a1f0224664c518c7482b9c9fb35bb', 'inventory', '{"slots":[{"id":"sword","n":1},{"id":"potion","n":5}],"owner":"bill"}', 1);
INSERT INTO public.sm_character_sections (character_id, name, data, version) VALUES ('5b3a1f0224664c518c7482b9c9fb35bb', 'wallet', '{"gold":500,"silver":5}', 1);
INSERT INTO public.sm_character_sections (character_id, name, data, version) VALUES ('5b3a1f0224664c518c7482b9c9fb35bb', 'location', '{"realm":"city","x":5,"y":2,"z":3}', 1);
INSERT INTO public.sm_character_sections (character_id, name, data, version) VALUES ('5b3a1f0224664c518c7482b9c9fb35bb', 'knowledge', '{"crafting":["forge"],"alchemy":5}', 1);
INSERT INTO public.sm_character_sections (character_id, name, data, version) VALUES ('1b3a8710f69b4b54ad447873b19ee370', 'card', 'Elf - Ranger - Lv 6', 1);
INSERT INTO public.sm_character_sections (character_id, name, data, version) VALUES ('1b3a8710f69b4b54ad447873b19ee370', 'profile', '{"name":"cleo","race":"elf","class":"ranger","look":{"hair":6}}', 1);
INSERT INTO public.sm_character_sections (character_id, name, data, version) VALUES ('1b3a8710f69b4b54ad447873b19ee370', 'inventory', '{"slots":[{"id":"sword","n":1},{"id":"potion","n":6}],"owner":"cleo"}', 1);
INSERT INTO public.sm_character_sections (character_id, name, data, version) VALUES ('1b3a8710f69b4b54ad447873b19ee370', 'wallet', '{"gold":600,"silver":6}', 1);
INSERT INTO public.sm_character_sections (character_id, name, data, version) VALUES ('1b3a8710f69b4b54ad447873b19ee370', 'knowledge', '{"crafting":["forge"],"alchemy":6}', 1);
INSERT INTO public.sm_character_sections (character_id, name, data, version) VALUES ('36ebe2a75f754d7c8728799bc72bd96f', 'card', 'Elf - Ranger - Lv 8', 1);
INSERT INTO public.sm_character_sections (character_id, name, data, version) VALUES ('36ebe2a75f754d7c8728799bc72bd96f', 'profile', '{"name":"void","race":"elf","class":"ranger","look":{"hair":8}}', 1);
INSERT INTO public.sm_character_sections (character_id, name, data, version) VALUES ('36ebe2a75f754d7c8728799bc72bd96f', 'inventory', '{"slots":[{"id":"sword","n":1},{"id":"potion","n":8}],"owner":"void"}', 1);
INSERT INTO public.sm_character_sections (character_id, name, data, version) VALUES ('36ebe2a75f754d7c8728799bc72bd96f', 'wallet', '{"gold":800,"silver":8}', 1);
INSERT INTO public.sm_character_sections (character_id, name, data, version) VALUES ('36ebe2a75f754d7c8728799bc72bd96f', 'location', '{"realm":"city","x":8,"y":2,"z":3}', 1);
INSERT INTO public.sm_character_sections (character_id, name, data, version) VALUES ('36ebe2a75f754d7c8728799bc72bd96f', 'knowledge', '{"crafting":["forge"],"alchemy":8}', 1);
INSERT INTO public.sm_character_sections (character_id, name, data, version) VALUES ('252f2428eb1042e8970c07622c198330', 'card', 'Elf - Ranger - Lv 2', 1);
INSERT INTO public.sm_character_sections (character_id, name, data, version) VALUES ('252f2428eb1042e8970c07622c198330', 'profile', '{"name":"bryn","race":"elf","class":"ranger","look":{"hair":2}}', 1);
INSERT INTO public.sm_character_sections (character_id, name, data, version) VALUES ('252f2428eb1042e8970c07622c198330', 'wallet', '{"gold":200,"silver":2}', 1);
INSERT INTO public.sm_character_sections (character_id, name, data, version) VALUES ('252f2428eb1042e8970c07622c198330', 'knowledge', '{"crafting":["forge"],"alchemy":2}', 1);
INSERT INTO public.sm_character_sections (character_id, name, data, version) VALUES ('ddc47b06fd9f456bbb608d868d3efc47', 'card', 'Elf - Ranger - Lv 1', 1);
INSERT INTO public.sm_character_sections (character_id, name, data, version) VALUES ('ddc47b06fd9f456bbb608d868d3efc47', 'profile', '{"name":"maria2","race":"elf","class":"ranger","look":{"hair":1}}', 1);
INSERT INTO public.sm_character_sections (character_id, name, data, version) VALUES ('ddc47b06fd9f456bbb608d868d3efc47', 'inventory', '{"slots":[{"id":"sword","n":1},{"id":"potion","n":1}],"owner":"maria2"}', 1);
INSERT INTO public.sm_character_sections (character_id, name, data, version) VALUES ('ddc47b06fd9f456bbb608d868d3efc47', 'wallet', '{"gold":100,"silver":1}', 1);
INSERT INTO public.sm_character_sections (character_id, name, data, version) VALUES ('ddc47b06fd9f456bbb608d868d3efc47', 'location', '{"realm":"city","x":1,"y":2,"z":3}', 1);
INSERT INTO public.sm_character_sections (character_id, name, data, version) VALUES ('ddc47b06fd9f456bbb608d868d3efc47', 'knowledge', '{"crafting":["forge"],"alchemy":1}', 1);
INSERT INTO public.sm_character_sections (character_id, name, data, version) VALUES ('e198b0702d5c4b9e8288857db22eaf8e', 'card', 'Elf - Ranger - Lv 1', 1);
INSERT INTO public.sm_character_sections (character_id, name, data, version) VALUES ('e198b0702d5c4b9e8288857db22eaf8e', 'profile', '{"name":"bi1l","race":"elf","class":"ranger","look":{"hair":1}}', 1);
INSERT INTO public.sm_character_sections (character_id, name, data, version) VALUES ('e198b0702d5c4b9e8288857db22eaf8e', 'inventory', '{"slots":[{"id":"sword","n":1},{"id":"potion","n":1}],"owner":"bi1l"}', 1);
INSERT INTO public.sm_character_sections (character_id, name, data, version) VALUES ('e198b0702d5c4b9e8288857db22eaf8e', 'wallet', '{"gold":100,"silver":1}', 1);
INSERT INTO public.sm_character_sections (character_id, name, data, version) VALUES ('e198b0702d5c4b9e8288857db22eaf8e', 'location', '{"realm":"city","x":1,"y":2,"z":3}', 1);
INSERT INTO public.sm_character_sections (character_id, name, data, version) VALUES ('e198b0702d5c4b9e8288857db22eaf8e', 'knowledge', '{"crafting":["forge"],"alchemy":1}', 1);
INSERT INTO public.sm_character_sections (character_id, name, data, version) VALUES ('c397380a8a52416da9fedeee77f89df4', 'card', 'Elf - Ranger - Lv 2', 1);
INSERT INTO public.sm_character_sections (character_id, name, data, version) VALUES ('c397380a8a52416da9fedeee77f89df4', 'profile', '{"name":"cato","race":"elf","class":"ranger","look":{"hair":2}}', 1);
INSERT INTO public.sm_character_sections (character_id, name, data, version) VALUES ('c397380a8a52416da9fedeee77f89df4', 'inventory', '{"slots":[{"id":"sword","n":1},{"id":"potion","n":2}],"owner":"cato"}', 1);
INSERT INTO public.sm_character_sections (character_id, name, data, version) VALUES ('c397380a8a52416da9fedeee77f89df4', 'wallet', '{"gold":200,"silver":2}', 1);
INSERT INTO public.sm_character_sections (character_id, name, data, version) VALUES ('c397380a8a52416da9fedeee77f89df4', 'location', '{"realm":"city","x":2,"y":2,"z":3}', 1);
INSERT INTO public.sm_character_sections (character_id, name, data, version) VALUES ('c397380a8a52416da9fedeee77f89df4', 'knowledge', '{"crafting":["forge"],"alchemy":2}', 1);
INSERT INTO public.sm_character_sections (character_id, name, data, version) VALUES ('d90bdab244c74d6db982925ec3ae8c0f', 'wallet', '{"gold":777,"silver":7}', 3);
INSERT INTO public.sm_character_sections (character_id, name, data, version) VALUES ('d90bdab244c74d6db982925ec3ae8c0f', 'location', '{"realm":"city","x":10,"y":2,"z":3}', 4);
INSERT INTO public.sm_character_sections (character_id, name, data, version) VALUES ('5a6b66d587cc4fa49fac332878d92ae6', 'wallet', '{"gold":42,"silver":0}', 2);
INSERT INTO public.sm_character_sections (character_id, name, data, version) VALUES ('5a6b66d587cc4fa49fac332878d92ae6', 'location', '{"realm":"city","x":1,"y":1,"z":1}', 3);
INSERT INTO public.sm_character_sections (character_id, name, data, version) VALUES ('252f2428eb1042e8970c07622c198330', 'inventory', '{"slots":[{"id":"axe","n":1}],"owner":"bryn"}', 2);
INSERT INTO public.sm_character_sections (character_id, name, data, version) VALUES ('252f2428eb1042e8970c07622c198330', 'location', '{"realm":"dungeon","x":0,"y":0,"z":0}', 3);
INSERT INTO public.sm_character_sections (character_id, name, data, version) VALUES ('1b3a8710f69b4b54ad447873b19ee370', 'location', '{"realm":"dungeon","x":5,"y":5,"z":5}', 2);
INSERT INTO public.sm_character_sections (character_id, name, data, version) VALUES ('d90bdab244c74d6db982925ec3ae8c0f', 'inventory', '{"slots":[{"id":"bow","n":1}],"owner":"aria"}', 2);


--
-- Data for Name: sm_characters; Type: TABLE DATA; Schema: public; Owner: -
--

INSERT INTO public.sm_characters (id, account_id, name, name_key, created_ms, last_played_ms, deleted_ms, version, epoch, last_nonce, last_transfer_id, lease_server, lease_generation, lease_realm, lease_state, lease_expires_ms, xfer_id, xfer_from_server, xfer_from_generation, xfer_from_realm, xfer_to_server, xfer_to_realm, xfer_created_ms, xfer_expires_ms, xfer_version) VALUES ('8b49f77d647944c095538ee27705de04', '4607cf8dbb1c4a78b5423b6a400b44b2', 'Maria', 'maria', 1800000000023, 1800000000023, 0, 1, 0, '', '', '', 0, '', 0, 0, '', '', 0, '', '', '', 0, 0, 0);
INSERT INTO public.sm_characters (id, account_id, name, name_key, created_ms, last_played_ms, deleted_ms, version, epoch, last_nonce, last_transfer_id, lease_server, lease_generation, lease_realm, lease_state, lease_expires_ms, xfer_id, xfer_from_server, xfer_from_generation, xfer_from_realm, xfer_to_server, xfer_to_realm, xfer_created_ms, xfer_expires_ms, xfer_version) VALUES ('5b3a1f0224664c518c7482b9c9fb35bb', '4607cf8dbb1c4a78b5423b6a400b44b2', 'Bill', 'bill', 1800000000024, 1800000000024, 0, 1, 0, '', '', '', 0, '', 0, 0, '', '', 0, '', '', '', 0, 0, 0);
INSERT INTO public.sm_characters (id, account_id, name, name_key, created_ms, last_played_ms, deleted_ms, version, epoch, last_nonce, last_transfer_id, lease_server, lease_generation, lease_realm, lease_state, lease_expires_ms, xfer_id, xfer_from_server, xfer_from_generation, xfer_from_realm, xfer_to_server, xfer_to_realm, xfer_created_ms, xfer_expires_ms, xfer_version) VALUES ('ddc47b06fd9f456bbb608d868d3efc47', 'ece676db15ca4e248023443797c72f9f', 'Mаria', 'mаria', 1800000000028, 1800000000028, 0, 1, 0, '', '', '', 0, '', 0, 0, '', '', 0, '', '', '', 0, 0, 0);
INSERT INTO public.sm_characters (id, account_id, name, name_key, created_ms, last_played_ms, deleted_ms, version, epoch, last_nonce, last_transfer_id, lease_server, lease_generation, lease_realm, lease_state, lease_expires_ms, xfer_id, xfer_from_server, xfer_from_generation, xfer_from_realm, xfer_to_server, xfer_to_realm, xfer_created_ms, xfer_expires_ms, xfer_version) VALUES ('e198b0702d5c4b9e8288857db22eaf8e', 'ece676db15ca4e248023443797c72f9f', 'Bi1l', 'bi1l', 1800000000029, 1800000000029, 0, 1, 0, '', '', '', 0, '', 0, 0, '', '', 0, '', '', '', 0, 0, 0);
INSERT INTO public.sm_characters (id, account_id, name, name_key, created_ms, last_played_ms, deleted_ms, version, epoch, last_nonce, last_transfer_id, lease_server, lease_generation, lease_realm, lease_state, lease_expires_ms, xfer_id, xfer_from_server, xfer_from_generation, xfer_from_realm, xfer_to_server, xfer_to_realm, xfer_created_ms, xfer_expires_ms, xfer_version) VALUES ('c397380a8a52416da9fedeee77f89df4', '129925bf686d4cd08e214e5655514af9', 'Cato', 'cato', 1800000000030, 1800000000030, 0, 1, 0, '', '', '', 0, '', 0, 0, '', '', 0, '', '', '', 0, 0, 0);
INSERT INTO public.sm_characters (id, account_id, name, name_key, created_ms, last_played_ms, deleted_ms, version, epoch, last_nonce, last_transfer_id, lease_server, lease_generation, lease_realm, lease_state, lease_expires_ms, xfer_id, xfer_from_server, xfer_from_generation, xfer_from_realm, xfer_to_server, xfer_to_realm, xfer_created_ms, xfer_expires_ms, xfer_version) VALUES ('d90bdab244c74d6db982925ec3ae8c0f', '4607cf8dbb1c4a78b5423b6a400b44b2', 'Aria', 'aria', 1800000000020, 1800000000130, 0, 4, 1, 'n3', '', 'city-1', 1, 'city', 1, 1800000045130, '', '', 0, '', '', '', 0, 0, 0);
INSERT INTO public.sm_characters (id, account_id, name, name_key, created_ms, last_played_ms, deleted_ms, version, epoch, last_nonce, last_transfer_id, lease_server, lease_generation, lease_realm, lease_state, lease_expires_ms, xfer_id, xfer_from_server, xfer_from_generation, xfer_from_realm, xfer_to_server, xfer_to_realm, xfer_created_ms, xfer_expires_ms, xfer_version) VALUES ('5a6b66d587cc4fa49fac332878d92ae6', '4607cf8dbb1c4a78b5423b6a400b44b2', 'Zoë O''Neil', 'zoë o''neil', 1800000000021, 1800000000220, 0, 3, 1, 'z2', '', '', 0, '', 0, 0, '', '', 0, '', '', '', 0, 0, 0);
INSERT INTO public.sm_characters (id, account_id, name, name_key, created_ms, last_played_ms, deleted_ms, version, epoch, last_nonce, last_transfer_id, lease_server, lease_generation, lease_realm, lease_state, lease_expires_ms, xfer_id, xfer_from_server, xfer_from_generation, xfer_from_realm, xfer_to_server, xfer_to_realm, xfer_created_ms, xfer_expires_ms, xfer_version) VALUES ('02d360c842aa4785a1aa8dd81466d30c', '4607cf8dbb1c4a78b5423b6a400b44b2', 'Old Hero', 'old hero', 1800000000022, 1800000000022, 1800000000300, 1, 0, '', '', '', 0, '', 0, 0, '', '', 0, '', '', '', 0, 0, 0);
INSERT INTO public.sm_characters (id, account_id, name, name_key, created_ms, last_played_ms, deleted_ms, version, epoch, last_nonce, last_transfer_id, lease_server, lease_generation, lease_realm, lease_state, lease_expires_ms, xfer_id, xfer_from_server, xfer_from_generation, xfer_from_realm, xfer_to_server, xfer_to_realm, xfer_created_ms, xfer_expires_ms, xfer_version) VALUES ('252f2428eb1042e8970c07622c198330', 'ece676db15ca4e248023443797c72f9f', 'Bryn', 'bryn', 1800000000027, 1800000000450, 0, 3, 1, 'b2', '', 'city-1', 1, 'city', 2, 1800000060450, 'cf205bbb3a25423f839cc3f1b07d77d9', 'city-1', 1, 'city', 'dungeon-1', 'dungeon:7', 1800000000450, 1800000060450, 3);
INSERT INTO public.sm_characters (id, account_id, name, name_key, created_ms, last_played_ms, deleted_ms, version, epoch, last_nonce, last_transfer_id, lease_server, lease_generation, lease_realm, lease_state, lease_expires_ms, xfer_id, xfer_from_server, xfer_from_generation, xfer_from_realm, xfer_to_server, xfer_to_realm, xfer_created_ms, xfer_expires_ms, xfer_version) VALUES ('36ebe2a75f754d7c8728799bc72bd96f', '4607cf8dbb1c4a78b5423b6a400b44b2', 'Void Walker', 'void walker', 1800000000026, 1800000000600, 0, 1, 1, '', '', 'dungeon-1', 1, 'dungeon:3', 1, 1800000045600, '', '', 0, '', '', '', 0, 0, 0);
INSERT INTO public.sm_characters (id, account_id, name, name_key, created_ms, last_played_ms, deleted_ms, version, epoch, last_nonce, last_transfer_id, lease_server, lease_generation, lease_realm, lease_state, lease_expires_ms, xfer_id, xfer_from_server, xfer_from_generation, xfer_from_realm, xfer_to_server, xfer_to_realm, xfer_created_ms, xfer_expires_ms, xfer_version) VALUES ('1b3a8710f69b4b54ad447873b19ee370', '4607cf8dbb1c4a78b5423b6a400b44b2', 'Cleo', 'cleo', 1800000000025, 1800000000900, 0, 2, 2, 'c1', '9863dc7399a44c7c90c205feb9cc3d3f', 'dungeon-1', 2, 'dungeon:9', 1, 1800000045900, '', '', 0, '', '', '', 0, 0, 0);


--
-- Data for Name: sm_hosts; Type: TABLE DATA; Schema: public; Owner: -
--

INSERT INTO public.sm_hosts (server_id, generation, started_ms) VALUES ('city-1', 1, 1800000000000);
INSERT INTO public.sm_hosts (server_id, generation, started_ms) VALUES ('dungeon-1', 2, 1800000000700);


--
-- Data for Name: sm_meta; Type: TABLE DATA; Schema: public; Owner: -
--

INSERT INTO public.sm_meta (key, value) VALUES ('schema_version', '1');


--
-- Name: sm_audit_id_seq; Type: SEQUENCE SET; Schema: public; Owner: -
--

SELECT pg_catalog.setval('public.sm_audit_id_seq', 29, true);


--
-- Name: sm_accounts sm_accounts_name_key_key; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.sm_accounts
    ADD CONSTRAINT sm_accounts_name_key_key UNIQUE (name_key);


--
-- Name: sm_accounts sm_accounts_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.sm_accounts
    ADD CONSTRAINT sm_accounts_pkey PRIMARY KEY (id);


--
-- Name: sm_audit sm_audit_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.sm_audit
    ADD CONSTRAINT sm_audit_pkey PRIMARY KEY (id);


--
-- Name: sm_character_sections sm_character_sections_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.sm_character_sections
    ADD CONSTRAINT sm_character_sections_pkey PRIMARY KEY (character_id, name);


--
-- Name: sm_characters sm_characters_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.sm_characters
    ADD CONSTRAINT sm_characters_pkey PRIMARY KEY (id);


--
-- Name: sm_hosts sm_hosts_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.sm_hosts
    ADD CONSTRAINT sm_hosts_pkey PRIMARY KEY (server_id);


--
-- Name: sm_meta sm_meta_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.sm_meta
    ADD CONSTRAINT sm_meta_pkey PRIMARY KEY (key);


--
-- Name: ix_sm_audit_character; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_sm_audit_character ON public.sm_audit USING btree (character_id, id);


--
-- Name: ix_sm_characters_account; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_sm_characters_account ON public.sm_characters USING btree (account_id);


--
-- Name: ux_sm_characters_name; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_sm_characters_name ON public.sm_characters USING btree (name_key) WHERE (deleted_ms = 0);


--
-- PostgreSQL database dump complete
--


