# 💰 ExPerT — Personal Expense Tracker

A **Blazor Server** web app for tracking personal expenses, managing budgets, and visualizing spending — styled like a coffee-shop receipt, in a warm mocha palette.

![.NET 10](https://img.shields.io/badge/.NET-10.0-purple) ![Tailwind CSS](https://img.shields.io/badge/Tailwind_CSS-v4-blue) ![SQLite](https://img.shields.io/badge/Database-SQLite-green)

---

## ✨ Features

| Feature | Description |
|---|---|
| **Auth** | Sign up, log in, demo account (`demo@expert.app` / `Expert123!`) |
| **Categories** | Create custom categories with colors, icons, and budget limits |
| **Budgets** | Weekly or monthly budgets per category with over-budget warnings |
| **Expenses** | Add, edit, delete expenses with category, date, and notes; grouped by day |
| **Dashboard** | Spending chart, printed budget receipt, recent expenses, category breakdown |
| **CSV Export** | Download filtered expenses as a `.csv` file |
| **Budget Preview** | See projected budget impact before saving an expense |
| **Account Settings** | Update profile, change password, set currency preference |
| **Sample Data** | One-click generator to populate your account with test data |
| **Currency Support** | USD, PHP, EUR, GBP, JPY, CAD, AUD |
| **Database** | Local-first **SQLite** (`expert.db`) with optional **Supabase** sync |
| **Offline-First Sync** | Works out-of-the-box offline; mirrors to Supabase automatically when configured & online |
| **Terminal Sync CLI** | `dotnet run -- sync` & `dotnet run -- sync --status` (no UI clutter) |

---

## ☁️ Optional Supabase Setup (Local-First + Offline Sync)

ExPerT runs **purely on local SQLite (`expert.db`) by default** — anyone cloning the repository can run `dotnet run` immediately without any API keys.

When you (or a client) want cloud backup & sync with **Supabase**:

1. **Create a Supabase project** at [supabase.com](https://supabase.com).
2. Open your Supabase **SQL Editor**, paste the contents of [`supabase/schema.sql`](supabase/schema.sql), and run it to create `app_users`, `categories`, and `expenses`.
3. Copy `appsettings.Development.json.example` to `appsettings.Development.json` (already in `.gitignore`) and fill in your **Project URL** and **API Key** (`Settings -> API`):
   ```json
   {
     "Supabase": {
       "Url": "https://YOUR_PROJECT_REF.supabase.co",
       "ApiKey": "YOUR_SUPABASE_PUBLISHABLE_OR_ANON_KEY",
       "AutoSyncIntervalSeconds": 30
     }
   }
   ```
   *(Or store them with `dotnet user-secrets set "Supabase:Url" "..."` and `dotnet user-secrets set "Supabase:ApiKey" "..."`.)*
4. Run a terminal sync check anytime:
   ```bash
   # Check SQLite vs Supabase sync status
   dotnet run -- sync --status

   # Push pending local rows & pull updates from Supabase
   dotnet run -- sync
   ```

### How Offline-First + Write-Through Works
- **When online:** Every sign-up, category change, or expense edit/delete writes to local SQLite first (~1ms), then immediately mirrors to Supabase.
- **When offline:** If internet drops or Supabase is unreachable, writes still succeed locally in SQLite and stay queued as `PendingUpsert` / `PendingDelete`.
- **When internet returns:** Background auto-sync (every 30s) or `dotnet run -- sync` pushes queued changes and pulls newer updates automatically.

---

## 🚀 Getting Started

### Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)
- [Node.js](https://nodejs.org/) (v18+)

### Setup

```bash
# 1. Install Node dependencies (Tailwind CSS)
npm install

# 2. Build Tailwind CSS (required after any change to Styles/app.css or to classes used in .razor files)
npm run build:css

# 3. Run the app
dotnet watch
```

The app will be available at **http://localhost:5251** (or the port shown in console).

### Development Workflow

Run these in **two separate terminals** for live reload:

```bash
# Terminal 1 — Tailwind watcher (recompiles CSS on file changes)
npm run watch:css

# Terminal 2 — .NET hot reload
dotnet watch
```

---

## 🏗️ Project Structure

```
ExPerT/
├── Components/
│   ├── Layout/           # MainLayout, AuthLayout, NavMenu, ReconnectModal
│   ├── Pages/            # Home, Expenses, Categories, Account, Auth, Signup
│   ├── Shared/           # ExpenseModal, DonutChart, BudgetBadge, CategoryIcon, AuthAside
│   ├── App.razor         # Root component
│   ├── Routes.razor      # Routing with auth
│   └── _Imports.razor
├── Data/
│   ├── AppDbContext.cs    # EF Core DbContext (SQLite)
│   └── DbInitializer.cs  # Schema creation & seeding
├── Models/
│   ├── User.cs
│   ├── Category.cs
│   ├── Expense.cs
│   ├── BudgetPeriod.cs
│   └── DashboardDtos.cs  # DTOs, view models, helpers
├── Services/
│   ├── AuthService.cs       # Registration, login, password
│   ├── CategoryService.cs   # Category CRUD + budget status
│   ├── ExpenseService.cs    # Expense CRUD + dashboard + CSV
│   ├── BudgetCalculator.cs  # Budget window & threshold math
│   └── UserSessionHelper.cs # Claims reading helpers
├── Styles/
│   └── app.css            # Tailwind v4 source (theme tokens + component classes)
├── wwwroot/
│   └── css/app.css        # Compiled Tailwind output (generated by `npm run build:css`)
├── Program.cs             # App startup & DI configuration
└── package.json           # npm scripts for Tailwind
```

---

## 🎨 Design System

The visual idea is a **coffee-shop receipt**: quiet paper panels do most of the work, one dark panel holds the spending chart, and the **budget receipt** on the dashboard (torn edge, dot leaders, prints in once on load) is the signature element. Ink outlines and hard shadows are kept for things you press (buttons, menus, dialogs) and for the two signature surfaces.

### Type

| Role | Font | Used for |
|---|---|---|
| Display | **Caprasimo** (single weight, never bold) | Page titles, panel titles, big totals |
| Text | **Figtree** 400–700 | Everything else, including amounts |

Change either family in the `@theme` block of [`Styles/app.css`](Styles/app.css) (`--font-display`, `--font-sans`) and in the Google Fonts link in `Components/App.razor`.

### Color

| Token | Hex | Usage |
|---|---|---|
| `espresso-950` | `#1A0F0A` | Text, primary buttons, the dark chart panel |
| `espresso-900` | `#2C1A12` | Outlines on buttons, icons, receipt |
| `mocha-700` / `mocha-600` | `#5C3A28` / `#734B36` | Links, button shadow |
| `caramel-300` | `#E2C3A8` | Chart bars, input focus shadow |
| `paper` | `#F3EBDF` | Page background (flat) |
| `receipt` | `#FFFCF6` | Panels, receipt, dialogs |
| `latte-300` / `latte-200` | `#DCCFBF` / `#EBE4DC` | Hairlines and dividers |
| `cocoa-600` / `cocoa-500` | `#4F3E34` / `#6B5A4F` | Secondary text (both pass 4.5:1 on paper) |
| `sage-600`, `amber-600`, `cherry-600` | | On track, near limit, over budget (always paired with text) |

### Component classes

Defined in `@layer components`, so Tailwind utilities can override them: `panel`, `ink-panel`, `receipt`, `receipt-dots`, `sticker`, `chip` (+ `chip-ok/near/over/none`), `meter`, `notice` (+ `notice-ok/warn/caution`), `ledger-row`, `ledger-day`, `mocha-btn-primary/secondary/danger/sm`, `mocha-input`, `field-label`, `page-title`, `panel-title`, `text-link`.

Keyboard focus is always visible, and animations respect `prefers-reduced-motion`.

---

## 🔧 Tech Stack

- **Framework:** Blazor Server (.NET 10)
- **CSS:** Tailwind CSS v4 + custom component classes
- **Database:** SQLite via EF Core
- **Auth:** Cookie authentication with password hashing (PBKDF2)
- **Charts:** Pure SVG and CSS (no JS library dependencies)

---

## 📝 npm Scripts

| Script | Command |
|---|---|
| `build:css` | Compiles `Styles/app.css` → `wwwroot/css/app.css` |
| `watch:css` | Same as build, but watches for changes |

---

## 🧪 Demo Account

Clicking **Try the demo account** on the sign-in page creates (if not already present) and signs into the demo user:

- **Email:** `demo@expert.app`
- **Password:** `Expert123!`
- Comes pre-loaded with 6 categories (including both monthly and weekly budgets) and 13 sample expenses
- The **Subscriptions** category intentionally exceeds its monthly budget (`$36.97 / $30.00`) to showcase over-budget alerts

---

## 📄 License

MIT
