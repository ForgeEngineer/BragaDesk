import { Routes } from '@angular/router';
import { demoFirstPage, demoOnly, registrationOpenGuard, signedInGuard, signedOutGuard } from './core/auth.guards';
import { Shell } from './pages/shell';

const authPages = () => import('./pages/auth-pages');
const lists = () => import('./pages/lists');
const records = () => import('./pages/record-pages');
const simple = () => import('./pages/simple-pages');
const demo = () => import('./pages/demo-pages');

export const routes: Routes = [
  // The public demo. Without it none of these matches.
  { path: '', pathMatch: 'full', title: 'A simple customer manager for small businesses', canMatch: [demoFirstPage], loadComponent: () => demo().then((m) => m.DemoFirstPage) },
  { path: 'register', title: 'Create an account', canMatch: [demoOnly], canActivate: [signedOutGuard], loadComponent: () => demo().then((m) => m.DemoRegisterPage) },
  { path: 'about-demo', title: 'About this demo', canMatch: [demoOnly], loadComponent: () => demo().then((m) => m.AboutDemoPage) },
  { path: 'demo-over', title: 'This demo is over', canMatch: [demoOnly], loadComponent: () => demo().then((m) => m.DemoOverPage) },
  { path: 'sign-in', title: 'Sign in', canActivate: [signedOutGuard], loadComponent: () => authPages().then((m) => m.SignInPage) },
  { path: 'register', title: 'Create an account', canActivate: [signedOutGuard, registrationOpenGuard], loadComponent: () => authPages().then((m) => m.RegisterPage) },
  // Open to anybody with a link. What the link is, is after the # and never in the address a server sees.
  { path: 'join', title: 'Join the team', loadComponent: () => import('./pages/link-pages').then((m) => m.JoinPage) },
  { path: 'reset', title: 'Choose a new password', loadComponent: () => import('./pages/link-pages').then((m) => m.ResetPage) },
  {
    path: '',
    component: Shell,
    canActivate: [signedInGuard],
    children: [
      { path: '', pathMatch: 'full', title: 'Today', loadComponent: () => import('./pages/today').then((m) => m.TodayPage) },
      { path: 'companies', title: 'Companies', loadComponent: () => lists().then((m) => m.CompaniesPage) },
      { path: 'companies/import', title: 'Import companies', loadComponent: () => import('./pages/import').then((m) => m.ImportPage) },
      { path: 'companies/:id', title: 'Company', loadComponent: () => records().then((m) => m.CompanyPage) },
      { path: 'people', title: 'People', loadComponent: () => lists().then((m) => m.PeoplePage) },
      { path: 'people/:id', title: 'Person', loadComponent: () => records().then((m) => m.PersonPage) },
      { path: 'deals', title: 'Deals', loadComponent: () => import('./pages/deals').then((m) => m.DealsPage) },
      { path: 'deals/:id', title: 'Deal', loadComponent: () => import('./pages/deal-page').then((m) => m.DealPage) },
      { path: 'activity', title: 'Activity', loadComponent: () => import('./pages/activity').then((m) => m.ActivityPage) },
      { path: 'settings', title: 'Settings', loadComponent: () => import('./pages/settings').then((m) => m.SettingsPage) },
      { path: 'settings/team', pathMatch: 'full', redirectTo: '/team' }, // where it was before
      { path: 'team', title: 'Team', loadComponent: () => import('./pages/team').then((m) => m.TeamPage) },
      { path: 'team/:id/tasks', title: 'Open tasks', loadComponent: () => import('./pages/team-tasks').then((m) => m.TeamTasksPage) },
      { path: 'help', title: 'Help', loadComponent: () => import('./pages/help').then((m) => m.HelpPage) },
      { path: 'help/:topic', title: 'Help', loadComponent: () => import('./pages/help').then((m) => m.HelpTopicPage) },
      { path: 'about', title: 'About', loadComponent: () => import('./pages/about').then((m) => m.AboutPage) },
      { path: '**', title: 'Page not found', loadComponent: () => simple().then((m) => m.NotFoundPage) },
    ],
  },
];
