import api from './api';
import type {
  PaginatedResponse,
  PaginationParams,
  User,
  UserProfile,
  Friendship,
  Hashtag,
  Post,
} from '@/types';

const BASE = 'v1/profile';

export const userService = {
  getProfile(username: string) {
    return api.get<UserProfile>(`${BASE}/${username}`);
  },

  getProfileById(id: number, signal: AbortSignal) {
    return api.get<UserProfile>(`${BASE}/id/${id}`, { signal });
  },

  updateProfile(formData: FormData) {
    return api.put<User>(`${BASE}/me`, formData, {
      headers: { 'Content-Type': 'multipart/form-data' },
    });
  },

  getFriends(userId: number, params?: PaginationParams) {
    return api.get<PaginatedResponse<User>>(`v1/users/${userId}/friends`, { params });
  },

  getSuggested() {
    return api.get<User[]>('v1/users/suggested');
  },

  sendFriendRequest(userId: number) {
    return api.post<Friendship>(`v1/friendship/${userId}/friend-request`);
  },

  cancelFriendRequest(userId: number) {
    return api.delete(`v1/friendship/${userId}/friend-request`);
  },

  unfriend(userId: number) {
    return api.delete(`v1/friendship/${userId}/friend`);
  },

  respondFriendRequest(requestId: number, accept: boolean) {
    return api.patch(`v1/friendship/${requestId}`, {
      status: accept ? 'accepted' : 'declined',
    });
  },

  respondFriendRequestByUserId(requesterId: number, accept: boolean) {
    return api.patch(`v1/friendship/${requesterId}/respond`, {
      status: accept ? 'accepted' : 'declined',
    });
  },

  getFriendRequests(params?: PaginationParams) {
    return api.get<PaginatedResponse<Friendship>>('v1/friendship/requests', { params });
  },

  getSentFriendRequests(params?: PaginationParams) {
    return api.get<PaginatedResponse<Friendship>>('v1/friendship/sent', { params });
  },

  searchUsers(query: string) {
    return api.get<User[]>('v1/search/users', { params: { query } });
  },

  searchPosts(query: string) {
    return api.get<Post[]>('v1/search/posts', { params: { query } });
  },

  searchHashtags(query: string) {
    return api.get<Hashtag[]>('v1/search/hashtags', { params: { query } });
  },
};
