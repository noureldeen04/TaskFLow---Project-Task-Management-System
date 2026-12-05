# TaskFlow

### Project & Task Management System

A web-based platform for project organization, task management, and team collaboration, built with ASP.NET Core MVC.

---

## Table of Contents

- [Project Information](#project-information)
- [Introduction](#introduction)
- [Core Areas](#core-areas)
- [Technology Stack](#technology-stack)
- [Application Structure](#application-structure)
- [Development Roadmap](#development-roadmap)
- [Team Members](#team-members)
- [Roles and Responsibilities](#roles-and-responsibilities)
- [Getting Started](#getting-started)
- [Documentation](#documentation)
- [Project Status](#project-status)

---

## Project Information

| **Field** | **Details** |
|:---|:---|
| Project Name | TaskFlow – Project & Task Management System |
| Instructor | Ayed Ali |
| Group Code | `YAT850A_CAI5_SWD5_S1_DEPI5` |
| Training Track | Full Stack .NET |
| Team Size | 6 Members |

## Introduction

TaskFlow is a web-based Project and Task Management System designed to help teams organize their work, manage projects, assign tasks, and track progress efficiently through a centralized platform.

The system aims to simplify team collaboration and improve productivity by providing project management tools for task assignment, status tracking, project progress monitoring, comments, and notifications.

TaskFlow is developed using ASP.NET Core MVC and Entity Framework Core, with Microsoft SQL Server as its database management system. The project applies Full Stack .NET development concepts, database design, object-oriented programming, and software architecture principles in a practical application.

## Core Areas

The project brings together the following application areas:

- **Workspaces and teams** — organize workspaces, teams, and members.
- **Project management** — create and organize projects, with project-level settings and permissions.
- **Kanban boards** — organize work into boards and columns.
- **Task management** — manage task status, priority, assignments, subtasks, labels, and custom fields.
- **Collaboration** — support comments, threaded replies, and file attachments.
- **Notifications and activity** — handle notifications and activity history.
- **Archiving** — support archiving projects and tasks.

> TaskFlow is an active development project. The presence of a model or module in the codebase does not necessarily mean every related workflow is complete.

## Technology Stack

| Area | Technology |
|:---|:---|
| Framework | .NET 10 |
| Web Application | ASP.NET Core MVC |
| Programming Language | C# |
| Data Access | Entity Framework Core 10 |
| Database | Microsoft SQL Server |
| Real-Time Communication | SignalR |
| Frontend | Bootstrap 5.3, HTML, CSS, JavaScript |
| Data Visualization | Chart.js |
| Version Control | Git |
| Source Code Management | GitHub |

## Application Structure

The solution follows an MVC-oriented structure:

- **Controllers / Views** — web endpoints and user-facing pages.
- **Models / Entities** — application entities and domain data.
- **Context** — Entity Framework Core database context and mappings.
- **Services** — business logic for projects, Kanban boards, and tasks.
- **Hubs** — SignalR hub endpoints for real-time notifications.
- **SYSTEM-DESIGN.md** — additional system design documentation.

## Development Roadmap

The project is organized into seven phases, covering requirements analysis, implementation, collaboration, testing, and deployment.

| Phase | Activities | Deliverables |
|:---:|:---|:---|
| 01 | Requirements Analysis & Database Design | Requirements Document & ERD |
| 02 | MVC Setup & Database Configuration | Project Structure & Database |
| 03 | Authentication & Team Management | Login, Registration & Workspace Management |
| 04 | Project & Task Management | Projects, Boards & Tasks |
| 05 | Collaboration Features | Comments, Attachments & Notifications |
| 06 | Reporting & Analytics | Dashboard, Charts & Gantt View |
| 07 | Testing, Integration & Deployment | Final Application & Documentation |

## Team Members

| No. | Team Member |
|:---:|:---|
| 01 | Nour-Eldeen Kamal Zoubaa |
| 02 | Ahmed Essam Farag Mostafa |
| 03 | Julie Wissam William |
| 04 | Shahd Hany Mohamed |
| 05 | Mahmoud Mohamed Abd El-Fatah |
| 06 | Mennatallah Mohamed Mohamed |

## Roles and Responsibilities

The following table documents the feature assignments provided for the six project members.

### Ahmed Essam Farag Mostafa
**Authentication & Roles**

- User registration and login
- User roles: Admin and User
- Basic permission service

### Shahd Hany Mohamed
**Workspace & Teams**

- Workspaces
- Teams and members
- Email invitations
- Member activity tracking
- Workspace and team permissions

### Nour-Eldeen Kamal Zoubaa
**Projects | Team Coordinator**

- Database manipulation
- Project creation
- Project templates:
  - Basic
  - Agile
  - Scrum

### Julie Wissam William
**Project Settings & Dashboard**

**Dashboard & Analytics**

- Chart.js visualizations
- Tasks by status (pie chart)
- Project progress (progress bars)
- Team member workload (bar chart)
- Overdue task highlighting
- Sprint velocity charts
- Burndown and burnup charts

**Project Settings**

- Project settings
- View and edit permissions
- Archive and restore projects

### Mennatallah Mohamed Mohamed
**Boards & Tasks | Part I**

- Kanban board
- Create, edit, delete, and archive tasks
- Task status and priority
- Task assignees
- Drag-and-drop functionality

### Mahmoud Mohamed Abd El-Fatah
**Boards & Tasks | Part II, Comments & Attachments**

- Subtasks and custom fields
- Comment threads and replies
- File attachments
- @Mentions
- Rich-text comments
- WIP limits and swimlanes

## Getting Started

### Prerequisites

- .NET 10 SDK
- Microsoft SQL Server
- A code editor such as Visual Studio or Visual Studio Code

### Clone the Repository

```bash
git clone https://github.com/noureldeen04/TaskFLow---Project-Task-Management-System.git
cd "TaskFLow---Project-Task-Management-System"
```

### Restore Dependencies

```bash
dotnet restore "TaskFlow-Project Managment System/TaskFlow-Project Managment System.csproj"
```

### Configure the Database

Before running the application, configure a valid SQL Server connection string for `WorkFlowContext`.

The current `WorkFlowContext.OnConfiguring` method contains a commented local connection-string example. Configure it with your own local development settings, for example:

```csharp
optionsBuilder.UseSqlServer(
    "Server=.;Database=TaskFlowDb;Trusted_Connection=True;TrustServerCertificate=True;");
```

Use your own SQL Server settings. **Never commit real passwords, tokens, or production connection strings.**

### Run the Application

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

<div align="center">

**TaskFlow**

*Organize Projects. Coordinate Teams. Track Progress.*

**Full Stack .NET Development Project**

</div>
