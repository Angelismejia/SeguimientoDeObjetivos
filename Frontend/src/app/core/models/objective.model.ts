export type ObjectiveStatus = 'Pending' | 'InProgress' | 'Completed' | 'Cancelled';

export interface Objective {
  id: number;
  title: string;
  description?: string;
  status: ObjectiveStatus;
  progressPercentage: number;
  isPrimary: boolean;
  isPrivate: boolean;
  categoryId?: number;
  /** Con cuantas tareas el usuario dijo "todavia no" a darlo por terminado. */
  completionAskedAtTaskCount?: number | null;
  categoryName?: string;
  startDate?: string;
  endDate?: string;
  userId: number;
  createdAt: string;
  updatedAt?: string | null;
}

export interface CreateObjectiveDto {
  title: string;
  description?: string;
  categoryId?: number;
  /** Con cuantas tareas el usuario dijo "todavia no" a darlo por terminado. */
  completionAskedAtTaskCount?: number | null;
  startDate?: string;
  endDate?: string;
}

export interface UpdateObjectiveDto {
  title?: string;
  description?: string;
  status?: ObjectiveStatus;
  progressPercentage?: number;
  categoryId?: number;
  /** Con cuantas tareas el usuario dijo "todavia no" a darlo por terminado. */
  completionAskedAtTaskCount?: number | null;
  startDate?: string;
  endDate?: string;
}

/** Un objetivo del feed de Comunidad, con su dueño y sus reacciones. */
export interface CommunityFeedItem {
  objective: Objective;
  owner: { id: number; username: string; name: string; profilePhotoUrl?: string | null };
  social: ObjectiveSocial;
  /**
   * Cuando paso algo con el objetivo (su ultima edicion, o su creacion si nunca
   * se edito). Ordena el feed, se muestra como "hace 2 h" y es la mitad del
   * cursor para pedir la pagina siguiente.
   */
  feedDate: string;
}

/** Likes y comentarios de un objetivo, vistos por quien los pide. */
export interface ObjectiveSocial {
  objectiveId: number;
  likeCount: number;
  likedByMe: boolean;
  commentCount: number;
}

export interface ObjectiveComment {
  id: number;
  objectiveId: number;
  userId: number;
  username: string;
  name: string;
  profilePhotoUrl?: string | null;
  content: string;
  createdAt: string;
}
