export interface UserProfile {
  userId: string;
  email: string;
  displayName: string;
}

export interface Organization {
  organizationId: string;
  name: string;
  slug: string;
  role: 'Owner' | 'Admin' | 'Member';
  createdAtUtc: string;
}

export interface Project {
  projectId: string;
  organizationId: string;
  name: string;
  description: string | null;
  status: 'Active' | 'Archived';
  createdAtUtc: string;
  updatedAtUtc: string;
}

export type TaskStatus = 'Todo' | 'InProgress' | 'Done';
export type TaskPriority = 'Low' | 'Medium' | 'High' | 'Urgent';

export interface WorkTask {
  taskId: string;
  organizationId: string;
  projectId: string;
  title: string;
  description: string | null;
  status: TaskStatus;
  priority: TaskPriority;
  createdAtUtc: string;
  updatedAtUtc: string;
  createdByUserId: string;
  assigneeUserId: string | null;
  version: number;
}

export interface CreateProjectRequest {
  name: string;
  description?: string;
}

export interface CreateTaskRequest {
  title: string;
  description?: string;
  priority?: TaskPriority;
  assigneeUserId?: string | null;
}

export interface UpdateTaskRequest {
  title: string;
  description?: string;
  priority: TaskPriority;
  version: number;
}
