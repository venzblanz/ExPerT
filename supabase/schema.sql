-- Supabase PostgreSQL schema (run once in SQL Editor)

create table if not exists public.app_users (
    id bigserial primary key,
    sync_id uuid not null unique,
    full_name varchar(80) not null,
    email varchar(150) not null unique,
    password_hash text not null,
    currency_code varchar(10) not null default 'USD',
    created_at timestamptz not null default now(),
    updated_at_utc timestamptz not null default now(),
    is_deleted boolean not null default false
);

create index if not exists ix_app_users_updated_at on public.app_users (updated_at_utc);

create table if not exists public.categories (
    id bigserial primary key,
    sync_id uuid not null unique,
    user_sync_id uuid not null references public.app_users(sync_id) on delete cascade,
    name varchar(50) not null,
    color_hex varchar(16) not null default '#5C3A28',
    icon varchar(32) not null default 'tag',
    budget_period integer not null default 0,
    budget_limit numeric(18, 2),
    created_at timestamptz not null default now(),
    updated_at_utc timestamptz not null default now(),
    is_deleted boolean not null default false
);

create unique index if not exists ix_categories_user_name_active
    on public.categories (user_sync_id, lower(name))
    where is_deleted = false;

create index if not exists ix_categories_updated_at on public.categories (updated_at_utc);

create table if not exists public.expenses (
    id bigserial primary key,
    sync_id uuid not null unique,
    user_sync_id uuid not null references public.app_users(sync_id) on delete cascade,
    category_sync_id uuid not null references public.categories(sync_id) on delete restrict,
    title varchar(100) not null,
    amount numeric(18, 2) not null check (amount > 0),
    expense_date date not null,
    notes varchar(300),
    created_at timestamptz not null default now(),
    updated_at_utc timestamptz not null default now(),
    is_deleted boolean not null default false
);

create index if not exists ix_expenses_user_date on public.expenses (user_sync_id, expense_date);
create index if not exists ix_expenses_updated_at on public.expenses (updated_at_utc);

-- Grants PostgREST API access; keep keys out of public repos.
grant usage on schema public to anon, authenticated;
grant select, insert, update, delete on table public.app_users, public.categories, public.expenses to anon, authenticated;
grant usage, select on sequence public.app_users_id_seq, public.categories_id_seq, public.expenses_id_seq to anon, authenticated;
