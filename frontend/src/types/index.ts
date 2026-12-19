export interface User {
  id: number;
  userName: string;
  email: string;
  fullName: string | null;
  bio: string | null;
  avatarUrl: string | null;
  createdAt: string;
  updatedAt: string | null;
  roles: string[];
  isBlocked?: boolean;
}

export interface UserProfile extends User {
  postsCount: number;
  friendsCount: number;
  friendshipStatus: FriendshipStatus | null;
  friendshipRequestId: number | null;
  isRequester: boolean | null;
}

export interface Post {
  id: number;
  userId: number;
  content: string | null;
  createdAt: string;
  updatedAt: string | null;
  user: User;
  commentsCount: number;
  likesCount: number;
  sharesCount: number;
  isLiked: boolean;
  hashtags: string[];
  images: PostImage[];
}
export interface PostImage {
  id: number;
  imageUrl: string;
  sortOrder: number;
}

export interface CreatePostDto {
  content?: string;
  image?: File;
}

export interface Comment {
  id: number;
  content: string | null;
  createdAt: string;
  updatedAt: string | null;
  user: User;
}

export interface CreateCommentDto {
  postId: number;
  content: string;
}

export interface Like {
  id: number;
  postId: number;
  userId: number;
  createdAt: string;
}

export interface Story {
  id: number;
  userId: number;
  mediaUrl: string | null;
  caption: string | null;
  mediaType: "Image" | "Video";
  expiresAt: string;
  createdAt: string;
  user: User;
  viewsCount: number;
  isViewed: boolean;
}

export interface StoryGroup {
  user: User;
  stories: Story[];
  hasUnviewed: boolean;
}

export interface StoryHighlight {
  id: number;
  userId: number;
  title: string;
  coverUrl: string | null;
  stories: Story[];
  createdAt: string;
}

export type FriendshipStatus = "pending" | "accepted" | "declined";

export interface Friendship {
  id: number;
  requesterId: number;
  addresseeId: number;
  status: FriendshipStatus;
  createdAt: string;
  requester: User;
  addressee: User;
}

export type NotificationType =
  | "FriendRequestReceived"
  | "FriendRequestAccepted"
  | "NewMessage"
  | "PostLiked"
  | "PostCommented"
  | "PostSaved";

export interface Notification {
  id: number;
  userId: number;
  actorId: number | null;
  actorName: string | null;
  actorUsername: string | null;
  actorAvatar: string | null;
  type: NotificationType;
  referenceId: number | null;
  message: string | null;
  isRead: boolean;
  createdAt: string;
}

export interface Hashtag {
  id: number;
  tag: string;
  totalPost: number;
}

export interface ReportReason {
  id: number;
  code: string;
  name: string;
  description: string | null;
  severity: number;
  isActive: boolean;
  createdAt: string;
  updatedAt: string | null;
}

export type ReportStatus = "pending" | "reviewed" | "resolved";

export interface PostReport {
  id: number;
  postId: number;
  reporterId: number;
  reasonId?: number;
  reasonDetail: string | null;
  status: ReportStatus;
  createdAt: string;
  post: Post;
  reporter: User;
}

export interface AdminReport {
  id: number;
  reason: string | null;
  reasonDetail: string | null;
  status: ReportStatus;
  createdAt: string;
  reporter: {
    id: number;
    userName: string;
    avatarUrl: string | null;
  };
  post: {
    id: number;
    content: string | null;
    user: {
      id: number;
      userName: string;
      avatarUrl: string | null;
    };
    images: { imageUrl: string }[];
  };
}

export interface SharePost {
  id: number;
  userId: number;
  postId: number;
  caption: string | null;
  createdAt: string;
  user: User;
  post: Post;
}

export interface LoginDto {
  usernameOrEmail: string;
  password: string;
}

export interface RegisterDto {
  username: string;
  email: string;
  password: string;
  fullName?: string;
}

export interface SendSignupOtpDto {
  username: string;
  email: string;
  password: string;
  fullName?: string;
}

export interface VerifySignupOtpDto {
  email: string;
  otpCode: string;
}

export interface GoogleLoginRequestDto {
  idToken: string;
}

export interface AuthResponse {
  message: string;
  userId: number;
  username: string;
  email: string;
  roles: string[];
}

export interface PaginatedResponse<T> {
  data: T[];
  page: number;
  items: T[];
  pageNumber: number;
  pageSize: number;
  totalCount: number;
  totalPages: number;
  hasNextPage: boolean;
  hasPreviousPage: boolean;
}

export interface PaginationParams {
  pageNumber?: number;
  pageSize?: number;
}

export interface ApiResponse<T> {
  data: T;
  message: string;
  statusCode: number;
  success: boolean;
}

export type SearchType = "people" | "posts" | "tags";

export interface SearchParams extends PaginationParams {
  query: string;
  type?: SearchType;
}

export interface SearchResults {
  users: User[];
  posts: Post[];
  hashtags: Hashtag[];
}
