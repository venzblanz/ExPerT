<div align="center">

# expert

_A personal expense tracker for managing budgets, daily spending, and scheduled bills._

[![.NET](https://img.shields.io/badge/.NET-10.0-512BD4?style=for-the-badge)](https://dotnet.microsoft.com/)
[![Blazor Server](https://img.shields.io/badge/Blazor-Server-3A2014?style=for-the-badge)](https://learn.microsoft.com/aspnet/core/blazor/)
[![Tailwind CSS](https://img.shields.io/badge/Tailwind_CSS-v4-06B6D4?style=for-the-badge)](https://tailwindcss.com/)
[![SQLite](https://img.shields.io/badge/Database-SQLite-003B57?style=for-the-badge)](https://www.sqlite.org/)

</div>

---

**expert** is a Blazor Server web application for tracking personal expenses, setting weekly or monthly category budgets, scheduling upcoming bills and reminders, and reviewing spending trends. It runs local-first on SQLite and optionally syncs to Supabase.

## Highlights

- **Interactive dashboard:** Review spending totals, daily spend timelines, remaining budgets, upcoming calendar events, recent expenses, and category breakdowns in one view.
- **Category budgets:** Create custom categories with icons, colors, and weekly or monthly spending limits, with live near-limit and over-budget alerts.
- **Live budget impact preview:** Preview how a new or edited expense affects a category's budget before saving.
- **Expense ledger and filters:** Search by title or notes, filter by category and date range, sort by date or amount, repeat entries in one click, and export filtered CSV files.
- **Calendar and events:** Schedule bills, subscriptions, paydays, savings goals, and reminders on a monthly calendar, and convert scheduled items into logged expenses in one click.
- **Global search shortcut:** Press `Ctrl+K` from anywhere to jump straight into expense search.
- **Guided onboarding and walkthrough:** First-time users get a quick currency and category setup wizard plus a skippable interactive app tour that can be replayed from Account & settings.
- **Private user ratings:** Built-in Rate us page stores per-user star ratings and sends private feedback to the database.
- **Local-first with optional Supabase sync:** Works offline out of the box with local SQLite (`expert.db`) and supports background or CLI syncing to Supabase when configured.

---

## Dashboard

The dashboard displays your selected period total, interactive daily spending bars, a sliding remaining budgets deck, custom month picker, upcoming events, recent expenses, and a single-card category budget overview.

![expert dashboard showing the spending overview, daily bar chart, remaining budgets deck, and quick insights](docs/screenshots/dashboard.jpg)

---

## Installation

### Prerequisites

| Requirement | Supported version | Notes |
| :--- | :--- | :--- |
| **.NET SDK** | `10.0+` | Required runtime and build toolchain |
| **Node.js** | `18+` | Used to compile Tailwind CSS v4 |
| **SQLite** | Bundled | Default local-first database (`expert.db`) |
| **Supabase** | Optional | Enables cloud backup and multi-device sync |

---

### Manual Setup

Clone the repository and enter the project directory:

```bash
git clone https://github.com/venzblanz/ExPerT.git
cd ExPerT
```

Install frontend build dependencies and compile Tailwind CSS:

```bash
npm install
npm run build:css
```

Start the development server:

```bash
dotnet run
```

Open [http://localhost:5251](http://localhost:5251) in your browser.

For active CSS development alongside .NET hot reload, run these in two terminals:

```bash
npm run watch:css
```

```bash
dotnet watch
```

---

## Environment Configuration

Local configuration can be placed in `appsettings.Development.json` (ignored by Git) or supplied through environment variables in production.

| Variable | Description |
| :--- | :--- |
| `Supabase__Url` | Optional Supabase project URL (for example `https://your-project-ref.supabase.co`). |
| `Supabase__ApiKey` | Optional Supabase secret API key (`sb_secret_...`) used server-side for REST sync. |
| `Supabase__AutoSyncIntervalSeconds` | Interval in seconds for background sync when Supabase is configured (default `30`). |

Example `appsettings.Development.json`:

```json
{
  "Supabase": {
    "Url": "https://YOUR_PROJECT_REF.supabase.co",
    "ApiKey": "YOUR_SUPABASE_SECRET_KEY",
    "AutoSyncIntervalSeconds": 30
  }
}
```

To enable Supabase sync, run [`supabase/schema.sql`](supabase/schema.sql) once in your Supabase SQL Editor, then verify sync from the terminal:

```bash
dotnet run -- sync --status
dotnet run -- sync
```

Do not commit `appsettings.Development.json`, API keys, passwords, or production credentials.

---

## Project Structure

```text
ExPerT/
├── Components/
│   ├── Layout/            # MainLayout, AuthLayout, NavMenu, ReconnectModal
│   ├── Pages/             # Home, Expenses, Categories, Calendar, Rate, Account, Auth, Signup
│   ├── Shared/            # ExpenseModal, OnboardingModal, DonutChart, BudgetBadge, BrandSprite
│   ├── App.razor          # Root HTML document and asset links
│   └── Routes.razor       # Blazor routing and authorization
├── Data/
│   ├── AppDbContext.cs    # EF Core DbContext (SQLite)
│   └── DbInitializer.cs   # Automatic schema initialization and starter data
├── Models/                # User, Category, Expense, CalendarEvent, UserFeedback, DTOs
├── Options/               # SupabaseOptions configuration binding
├── Services/              # Auth, Category, Expense, CalendarEvent, Feedback, and Supabase sync
├── Styles/
│   └── app.css            # Tailwind CSS v4 source and theme styles
├── docs/
│   └── screenshots/       # README screenshots
├── supabase/
│   └── schema.sql         # PostgreSQL schema for Supabase sync
├── wwwroot/
│   ├── css/app.css        # Compiled Tailwind output
│   ├── js/app.js          # Ctrl+K shortcut, drawer, scroll reveal, and guided tour
│   └── favicon.svg        # Browser tab icon
├── Program.cs             # App startup, authentication, and minimal API endpoints
└── package.json           # Tailwind build scripts
```

---

## Demo Account

Clicking **Try the demo account** on the login page creates and signs in to a local demo user:

- **Email:** `demo@expert.app`
- **Password:** `Expert123!`

The demo account comes pre-populated with starter categories, weekly and monthly budget limits, and sample expenses so you can explore charts and alerts immediately.

---

## Build Verification

Build CSS and compile the application with:

```bash
npm run build:css
dotnet build
```

---

## Deployment

Because expert is a .NET 10 Blazor Server application, deploy it to any host that supports .NET 10 or Docker containers (such as Render, Railway, or Fly.io).

Typical production configuration includes:

1. Build `wwwroot/css/app.css` with `npm run build:css` before publishing.
2. Set `Supabase__Url` and `Supabase__ApiKey` in your host's environment variables for persistent cloud sync.
3. Configure HTTPS and forwarded headers for authentication cookies behind your host's reverse proxy.

Do not commit production secrets or local `expert.db` files to the repository.

---

## Acknowledgments

Navigation drawer and dashboard presentation drew inspiration from [Dango](https://github.com/serifpersia/dango) and [ReNote](https://github.com/venzblanz/ReNote).

---

## License

expert is available under the MIT License.
