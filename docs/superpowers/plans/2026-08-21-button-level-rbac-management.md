# Button-Level RBAC Management Implementation Plan
> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Move user and role administration into dedicated management routes and enforce business-button permissions consistently in the React UI and ASP.NET Core API.

**Architecture:** Keep page, data, and action permissions in the existing role claims model. Add explicit permission dependencies in the server, map each mutating endpoint to its exact permission, and let the React shell derive navigation and button visibility from the same permission keys. Render role permissions as accessible pressed-state cards instead of checkboxes.

**Tech Stack:** .NET 9 minimal APIs, xUnit, React 19, TypeScript, Vite, Node test runner, CSS.

**Spec:** User-approved design in this task: independent user/role navigation, button-level RBAC, card-based permission selection, and readable permission identifiers.

## Global Constraints

- Preserve unrelated uncommitted changes in the shared checkout.
- Do not add a new UI component framework or router dependency.
- Every protected action is hidden in the UI and authorized again at its API endpoint.
- Permission names use 14px text, descriptions 12px, and identifiers 12px monospace.
- Permission selection uses buttons with `aria-pressed`; no checkbox is rendered.

---

### Task 1: Permission catalog and dependency expansion

**Files:**
- Modify: `src/YoloSafe.Server/Authentication/AuthConstants.cs`
- Modify: `src/YoloSafe.Server/Authentication/RoleService.cs`
- Create: `tests/YoloSafe.Server.Tests/YoloSafe.Server.Tests.csproj`
- Create: `tests/YoloSafe.Server.Tests/Authentication/PermissionDependenciesTests.cs`

**Interfaces:**
- Produces: page permissions `page.users` and `page.roles`, plus action permissions for alarm, camera, zone, inference, user, and role operations.
- Produces: `PermissionDependencies.Expand(IEnumerable<string>)` for consistent automatic prerequisite grants.

- [ ] Write tests proving action permissions add their required page and data permissions.
- [ ] Run the focused tests and observe failures against the current coarse catalog.
- [ ] Add the fine-grained catalog and dependency expansion.
- [ ] Run the focused tests and confirm they pass.

### Task 2: API endpoint authorization

**Files:**
- Modify: `src/YoloSafe.Server/Program.cs`
- Modify: `src/YoloSafe.Server/Authentication/AuthConstants.cs`
- Modify: `src/YoloSafe.Server/Endpoints/AlarmEndpoints.cs`
- Modify: `src/YoloSafe.Server/Endpoints/CameraEndpoints.cs`
- Modify: `src/YoloSafe.Server/Endpoints/UserEndpoints.cs`
- Modify: `src/YoloSafe.Server/Endpoints/RoleEndpoints.cs`
- Test: `tests/YoloSafe.Server.Tests/Authentication/EndpointPermissionTests.cs`

**Interfaces:**
- Consumes: fine-grained permission constants from Task 1.
- Produces: endpoint metadata requiring the exact business-action permission.

- [ ] Write endpoint metadata tests for create, update, delete, disposition, evidence, and permission-assignment routes.
- [ ] Run the tests and observe coarse-policy failures.
- [ ] Register exact policies and apply them to endpoints.
- [ ] Run the focused tests and confirm they pass.

### Task 3: Management navigation and dedicated pages

**Files:**
- Modify: `src/YoloSafe.Web/src/App.tsx`
- Modify: `src/YoloSafe.Web/src/components/ManagementShell.tsx`
- Modify: `src/YoloSafe.Web/src/pages/SettingsPage.tsx`
- Create: `src/YoloSafe.Web/src/pages/UserManagementPage.tsx`
- Create: `src/YoloSafe.Web/src/pages/RoleManagementPage.tsx`
- Modify: `src/YoloSafe.Web/src/services/authGateway.ts`
- Test: `src/YoloSafe.Web/tests/accessControl.test.ts`

**Interfaces:**
- Produces: `/users` and `/roles` routes, permission-filtered navigation groups, and a safe first-accessible-page fallback.

- [ ] Write Node tests for route permission mapping and unauthorized fallback behavior.
- [ ] Run the tests and observe missing route failures.
- [ ] Add the routes, grouped navigation, and dedicated page wrappers.
- [ ] Remove user and role components from SettingsPage.
- [ ] Run Node tests and TypeScript checking.

### Task 4: Professional user and role administration UI

**Files:**
- Modify: `src/YoloSafe.Web/src/components/UserManagement.tsx`
- Modify: `src/YoloSafe.Web/src/components/RoleManagement.tsx`
- Modify: `src/YoloSafe.Web/src/services/roleGateway.ts`
- Modify: `src/YoloSafe.Web/src/services/userGateway.ts`
- Modify: `src/YoloSafe.Web/src/pages/AlarmCenterPage.tsx`
- Modify: `src/YoloSafe.Web/src/pages/HistoryPage.tsx`
- Modify: `src/YoloSafe.Web/src/pages/SettingsPage.tsx`
- Modify: `src/YoloSafe.Web/src/styles.css`
- Test: `src/YoloSafe.Web/tests/accessControl.test.ts`

**Interfaces:**
- Consumes: `useAuth().can(permission)` and the fine-grained permission catalog.
- Produces: filtered user table, master-detail role editor, permission-card group actions, and button-level visibility.

- [ ] Extend tests for permission-card toggle and group selection helpers.
- [ ] Run tests and observe missing helper failures.
- [ ] Implement user search/filter controls and per-action buttons.
- [ ] Implement role master-detail editing with pressed-state permission cards and group grant/clear controls.
- [ ] Apply fine-grained button visibility across alarms, history, settings, users, and roles.
- [ ] Add responsive, focus-visible, contrast, and readable typography styles.
- [ ] Run frontend tests, type checking, production build, server tests, and Release solution build.
- [ ] Inspect the management routes in a browser at desktop and narrow viewport widths.
