import { BrowserRouter, Navigate, Outlet, Route, Routes } from 'react-router-dom';
import { AuthProvider, useAuth } from '../auth/AuthContext';
import { LoginPage, RegisterPage } from '../auth/AuthPages';
import { DashboardPage } from '../pages/DashboardPage';
import { OrganizationPage } from '../pages/OrganizationPage';
import { ProjectPage } from '../pages/ProjectPage';
import { TaskPage } from '../pages/TaskPage';
import { ToastProvider } from '../ui/ToastContext';
import { WorkspaceLayout } from './WorkspaceLayout';
import { LoadingState } from '../ui/Feedback';

export function App() {
  return <AuthProvider><ToastProvider><BrowserRouter><AppRoutes /></BrowserRouter></ToastProvider></AuthProvider>;
}

function AppRoutes() {
  const { user, loading } = useAuth();
  if (loading) return <div className="boot-screen"><div className="brand-mark">w</div><LoadingState label="Opening your workspace…" /></div>;
  return <Routes>
    <Route path="/login" element={<LoginPage />} />
    <Route path="/register" element={<RegisterPage />} />
    <Route element={user ? <WorkspaceLayout><Outlet /></WorkspaceLayout> : <Navigate to="/login" replace />}>
      <Route path="/" element={<DashboardPage />} />
      <Route path="/organizations/:organizationId" element={<OrganizationPage />} />
      <Route path="/organizations/:organizationId/projects/:projectId" element={<ProjectPage />} />
      <Route path="/organizations/:organizationId/projects/:projectId/tasks/:taskId" element={<TaskPage />} />
    </Route>
    <Route path="*" element={<Navigate to={user ? '/' : '/login'} replace />} />
  </Routes>;
}
