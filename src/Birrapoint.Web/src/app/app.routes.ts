import { Routes } from '@angular/router';

import { homeRedirectGuard } from './core/auth/home-redirect.guard';
import {
  brewerGuard,
  brewerRegistrationGuard,
  judgeGuard,
  judgeRegistrationGuard,
  organizerGuard,
  roleSelectGuard,
  settingsGuard,
} from './core/auth/role.guard';
import { CompetitionMonitorComponent } from './features/dashboard/competition-monitor.component';
import { CompetitionWizardComponent } from './features/competition-wizard/competition-wizard.component';
import { DiscrepancyAlertComponent } from './features/discrepancy/discrepancy-alert.component';
import { EvaluationSheetComponent } from './features/evaluation-sheet/evaluation-sheet.component';
import { JudgeTableOrderComponent } from './features/judge-tables/judge-table-order.component';
import { JudgeTablesListComponent } from './features/judge-tables/judge-tables-list.component';
import { OrganizerDashboardComponent } from './features/dashboard/organizer-dashboard.component';
import { ResultsDispatchComponent } from './features/results-dispatch/results-dispatch.component';
import { TableManagementComponent } from './features/table-management/table-management.component';
import { UserSettingsComponent } from './features/settings/user-settings.component';
import { WelcomeComponent } from './features/auth/welcome/welcome.component';
import { KeycloakHandoffComponent } from './features/auth/keycloak-handoff/keycloak-handoff.component';
import { RoleSelectComponent } from './features/auth/role-select/role-select.component';

export const routes: Routes = [
  // Keycloak handoff (visual transition, then redirect). Public but only used in browser after click.
  {
    path: 'auth/handoff',
    component: KeycloakHandoffComponent,
    data: { label: 'Acceso seguro' },
  },
  // Where every sign-up path comes back to (ADR-0049). No guard: it handles a missing session.
  {
    path: 'auth/return',
    loadComponent: () =>
      import('./features/auth/auth-return/auth-return.component').then(
        (m) => m.AuthReturnComponent,
      ),
    data: { label: 'Activar acceso' },
  },
  // Reached via resolveRoleLandingUrlTree (role-landing.ts) whenever a caller with several roles has
  // no ActiveRoleService choice yet this session, and via the "switch role" action of the shells.
  // roleSelectGuard sends anyone with fewer than two roles to their own landing.
  {
    path: 'select-role',
    canActivate: [roleSelectGuard],
    component: RoleSelectComponent,
    data: { label: 'Elegir rol' },
  },
  // Role-agnostic identity screen (Keycloak profile + realm roles) — reachable from every
  // workspace via BpPageShellComponent's fixed "Ajustes" action, so it lives at the top level.
  {
    path: 'settings',
    canActivate: [settingsGuard],
    component: UserSettingsComponent,
    data: { label: 'Ajustes' },
  },
  // Root: public login/register landing (WelcomeComponent) for unauthenticated callers.
  // homeRedirectGuard redirects an authenticated caller to their workspace; one without any role
  // stays and sees the variant that offers to become an organizer (FR-204).
  {
    path: '',
    pathMatch: 'full',
    canActivate: [homeRedirectGuard],
    component: WelcomeComponent,
  },
  // Anonymous pages (US47, US48): no guard, and lazy so they add nothing to the initial download.
  {
    path: 'concursos',
    loadComponent: () =>
      import('./features/public-competitions/public-competition-list.component').then(
        (m) => m.PublicCompetitionListComponent,
      ),
  },
  {
    path: 'concursos/:slug',
    loadComponent: () =>
      import('./features/public-competitions/public-competition-detail.component').then(
        (m) => m.PublicCompetitionDetailComponent,
      ),
  },
  // Where an erasure ends, already without a session (US81).
  {
    path: 'cuenta-borrada',
    loadComponent: () =>
      import('./features/settings/account-erased.component').then((m) => m.AccountErasedComponent),
    data: { label: 'Datos borrados' },
  },
  // Registration pages of a competition, at their definitive addresses (FR-202).
  {
    path: 'concursos/:slug/juez',
    canActivate: [judgeRegistrationGuard],
    loadComponent: () =>
      import('./features/registration/judge-application.component').then(
        (m) => m.JudgeApplicationComponent,
      ),
  },
  {
    path: 'concursos/:slug/cervezas',
    canActivate: [brewerRegistrationGuard],
    loadComponent: () =>
      import('./features/registration/beer-registration/beer-registration.component').then(
        (m) => m.BeerRegistrationComponent,
      ),
  },
  {
    path: 'brewer',
    canActivate: [brewerGuard],
    children: [
      {
        path: 'entries',
        loadComponent: () =>
          import('./features/brewer/brewer-entries.component').then(
            (m) => m.BrewerEntriesComponent,
          ),
      },
      {
        path: 'entries/:id',
        loadComponent: () =>
          import('./features/brewer/brewer-entry.component').then((m) => m.BrewerEntryComponent),
      },
      {
        path: 'payments/:id',
        loadComponent: () =>
          import('./features/brewer/brewer-payment.component').then(
            (m) => m.BrewerPaymentComponent,
          ),
      },
      { path: '', pathMatch: 'full', redirectTo: 'entries' },
    ],
  },
  {
    path: 'organizer',
    canActivate: [organizerGuard],
    children: [
      { path: 'dashboard', component: OrganizerDashboardComponent },
      {
        path: 'payments',
        loadComponent: () =>
          import('./features/organizer-payments/organizer-payments.component').then(
            (m) => m.OrganizerPaymentsComponent,
          ),
      },
      { path: 'competitions/new', component: CompetitionWizardComponent },
      { path: 'competitions/:id', component: CompetitionWizardComponent },
      { path: 'competitions/:id/tables', component: TableManagementComponent },
      { path: 'competitions/:id/monitor', component: CompetitionMonitorComponent },
      {
        path: 'competitions/:id/monitor/tables/:tableId',
        loadComponent: () =>
          import('./features/dashboard/table-progress.component').then(
            (m) => m.TableProgressComponent,
          ),
      },
      {
        path: 'competitions/:id/monitor/tables/:tableId/judges/:judgeId',
        loadComponent: () =>
          import('./features/dashboard/judge-evaluations.component').then(
            (m) => m.JudgeEvaluationsComponent,
          ),
      },
      { path: 'competitions/:id/dispatch', component: ResultsDispatchComponent },
      { path: '', pathMatch: 'full', redirectTo: 'dashboard' },
    ],
  },
  {
    path: 'judge',
    canActivate: [judgeGuard],
    children: [
      {
        path: 'applications',
        loadComponent: () =>
          import('./features/judge-applications/judge-applications.component').then(
            (m) => m.JudgeApplicationsComponent,
          ),
      },
      { path: 'tables', component: JudgeTablesListComponent },
      { path: 'tables/:tableId', component: JudgeTableOrderComponent },
      {
        path: 'tables/:tableId/samples/:beerEntryId',
        component: EvaluationSheetComponent,
      },
      { path: 'tables/:tableId/discrepancies', component: DiscrepancyAlertComponent },
      { path: '', pathMatch: 'full', redirectTo: 'tables' },
    ],
  },
  { path: '**', redirectTo: '' },
];
