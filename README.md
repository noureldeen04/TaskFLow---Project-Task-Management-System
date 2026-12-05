# TaskFlow

> A collaborative project and task management system built with ASP.NET Core MVC.

TaskFlow is a web application designed to help teams organize work in one place. It brings workspaces, teams, projects, Kanban boards, task tracking, and collaboration tools into a single workflow.

## Overview

The project is being developed as a practical Full Stack .NET application, with an emphasis on clean application structure, relational data modeling, and team collaboration.

## Core Areas

The current codebase contains domain models and application areas for:

- **Workspaces and teams** — organize people and workspaces.
- **Project management** — create and organize projects, with project-level settings and permissions.
- **Kanban boards** — organize work into boards and ordered columns.
- **Task management** — manage task status, priority, assignments, subtasks, labels, and custom fields.
- **Collaboration** — comments, threaded replies, and file attachments.
- **Notifications and activity** — notification handling and activity history.
- **Archiving** — archive support for projects and tasks.

> TaskFlow is an active development project. The presence of a model or module in the codebase does not necessarily mean every related workflow is complete.

## Tech Stack

| Area | Technology |
| --- | --- |
| Framework | .NET 10 |
| Web application | ASP.NET Core MVC |
| Language | C# |
| Data access | Entity Framework Core 10 |
| Database | Microsoft SQL Server |
| Real-time communication | SignalR |
| UI | Bootstrap 5.3, HTML, CSS, JavaScript |

## Application Structure

The solution follows an MVC-oriented structure:

- **Controllers / Views** — web endpoints and user-facing pages.
- **Models / Entities** — application entities and domain data.
- **Context** — Entity Framework Core database context and mappings.
- **Services** — business logic for projects, Kanban boards, and tasks.
- **Hubs** — SignalR hub endpoints for real-time notifications.
- **SYSTEM-DESIGN.md** — additional system design documentation.

## Getting Started

### Prerequisites

- .NET 10 SDK
- Microsoft SQL Server
- A code editor such as Visual Studio or Visual Studio Code

### Clone the repository

```bash
git clone https://github.com/noureldeen04/TaskFLow---Project-Task-Management-System.git
cd "TaskFLow---Project-Task-Management-System"
```

### Restore dependencies

```bash
dotnet restore "TaskFlow-Project Managment System/TaskFlow-Project Managment System.csproj"
```

### Configure the database

Before running the application, configure a valid SQL Server connection string for `WorkFlowContext`.

The current `WorkFlowContext.OnConfiguring` method contains a commented local connection-string example. Replace it with your local development configuration, for example:

```csharp
optionsBuilder.UseSqlServer(
    "Server=.;Database=TaskFlowDb;Trusted_Connection=True;TrustServerCertificate=True;");
```

Use your own SQL Server settings. **Never commit real passwords, tokens, or production connection strings.**

### Run the application

From the repository root:

```bash
dotnet run --project "TaskFlow-Project Managment System/TaskFlow-Project Managment System.csproj"
```

Use the local URL printed by the .NET CLI to open the application.

## Documentation

- [System Design](SYSTEM-DESIGN.md)

## Project Status

TaskFlow is a collaborative project under active development. Features, setup instructions, and documentation may evolve as the team continues implementation.

---

Built with **ASP.NET Core** and **Entity Framework Core**.
