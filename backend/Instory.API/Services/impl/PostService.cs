using Instory.API.DTOs;
using Instory.API.Exceptions;
using Instory.API.Helpers;
using Instory.API.Models;
using Instory.API.Repositories;
using Instory.API.Services;

public class PostService : IPostService
{
    private static readonly string[] AllowedImageTypes = ["image/jpeg", "image/png", "image/jpg", "image/gif", "image/webp"];

    private readonly IPostRepository _postRepository;
    private readonly IPostImageRepository _postImageRepository;

    private readonly ILikeRepository _likeRepository;
    private readonly IMediaService _mediaService;

    private readonly IHashtagService _hashtagService;

    private readonly ISharePostRepository _sharePostRepository;
    private readonly INotificationService _notificationService;
    private readonly IUnitOfWork _unitOfWork;
    public PostService(IPostRepository postRepository, IPostImageRepository postImageRepository, ILikeRepository likeRepository, IMediaService mediaService, IUnitOfWork unitOfWork, IHashtagService hashtagService, ISharePostRepository sharePostRepository, INotificationService notificationService)
    {
        _postRepository = postRepository;
        _postImageRepository = postImageRepository;
        _likeRepository = likeRepository;
        _mediaService = mediaService;
        _unitOfWork = unitOfWork;
        _hashtagService = hashtagService;
        _sharePostRepository = sharePostRepository;
        _notificationService = notificationService;
    }

    public async Task<PaginatedResult<PostResponseDTO>> GetAllPostsAsync(int currentUserId, int page, int pageSize)
    {
        var query = _postRepository.GetPostsAsync();

        var paginatedPosts = await PaginatedResult<Post>.CreateAsync(query, page, pageSize);

        var likedPostIds = await _likeRepository.GetLikePostIdsByUserIdAsync(currentUserId);

        return paginatedPosts.Map(p => new PostResponseDTO
        {
            Id = p.Id,
            UserId = p.UserId,
            Content = p.Content,
            LikesCount = p.LikeCount,
            CommentsCount = p.CommentCount,
            SharesCount = p.ShareCount,
            CreatedAt = p.CreatedAt,

            IsLiked = likedPostIds.Contains(p.Id),

            User = new UserDTO
            {
                UserName = p.User.UserName ?? string.Empty,
                AvatarUrl = p.User.AvatarUrl,
                FullName = p.User.FullName,
                CreatedAt = p.User.CreatedAt
            },
            Images = p.PostImages
            .OrderBy(pi => pi.SortOrder)
            .Select(pi => new PostImageDTO
            {
                Id = pi.Id,
                ImageUrl = pi.ImageUrl,
                SortOrder = pi.SortOrder
            })
            .ToList()
        });
    }

    public async Task<PostResponseDTO> CreatePostAsync(int userId, CreatePostRequestDTO request)
    {
        var validImages = request.Images?.Where(f => f.Length > 0).ToList() ?? [];
        if (string.IsNullOrWhiteSpace(request.Content) && validImages.Count == 0)
            throw new BadRequestException("Bài viết phải có nội dung hoặc ít nhất một ảnh.");
        if (validImages.Any(f => !AllowedImageTypes.Contains(f.ContentType)))
            throw new BadRequestException("File không hợp lệ (chỉ chấp nhận jpg, png, webp, gif).");

        await _unitOfWork.BeginTransactionAsync();

        try
        {
            var post = new Post
            {
                UserId = userId,
                Content = request.Content,
                AllowComment = request.AllowComment
            };

            await _postRepository.AddAsync(post);
            await _unitOfWork.SaveChangesAsync();

            await _hashtagService.ProcessHashtagsAsync(post.Id, request.Content ?? string.Empty);

            if (validImages.Count > 0)
            {
                var uploadTasks = validImages.Select(async (file, index) =>
                {
                    var imageUrl = await _mediaService.UploadFileAsync(file, "posts");

                    return new PostImage
                    {
                        PostId = post.Id,
                        ImageUrl = imageUrl,
                        SortOrder = index + 1
                    };
                });

                PostImage[] postImages = await Task.WhenAll(uploadTasks);

                if (postImages.Any())
                {
                    post.PostImages = postImages.ToList();
                    await _postImageRepository.AddRangeAsync(postImages);
                }
            }

            await _postRepository.SaveChangesAsync();

            await _unitOfWork.CommitTransactionAsync();

            try { await _notificationService.BroadcastNewPostAsync(post.Id, userId); }
            catch { /* realtime failure must not fail the committed post */ }

            return MapToResponseDTO(post);
        }
        catch (Exception)
        {
            await _unitOfWork.RollbackTransactionAsync();

            throw;
        }
    }
    public async Task<PostResponseDTO?> GetPostByIdAsync(int id)
    {
        var post = await _postRepository.GetByIdAsync(id);
        if (post == null)
        {
            return null;
        }
        return MapToResponseDTO(post);
    }

    public async Task<bool> DeletePostAsync(int userId, int postId)
    {
        var post = await _postRepository.GetByIdAsync(postId);
        if (post == null || post.UserId != userId)
        {
            return false;
        }

        post.IsDeleted = true;
        post.DeletedAt = DateTime.UtcNow;
        await _postRepository.SaveChangesAsync();
        return true;
    }

    public async Task<PaginatedResult<PostResponseDTO>> GetPostsByHashtagAsync(int currentUserId, string tag, int page, int pageSize)
    {
        tag = tag.Trim().ToLower();

        var likedPostIds = await _likeRepository.GetLikePostIdsByUserIdAsync(currentUserId);

        var query = _postRepository.GetPostsByHashtag(tag)
        .Select(p => new PostResponseDTO
        {
            Id = p.Id,
            UserId = p.UserId,
            Content = p.Content,
            LikesCount = p.LikeCount,
            CommentsCount = p.CommentCount,
            SharesCount = p.ShareCount,
            CreatedAt = p.CreatedAt,

            IsLiked = likedPostIds.Contains(p.Id),

            User = new UserDTO
            {
                Id = p.User.Id,
                UserName = p.User.UserName ?? string.Empty,
                AvatarUrl = p.User.AvatarUrl,
                FullName = p.User.FullName,
                CreatedAt = p.User.CreatedAt
            },
            Images = p.PostImages
            .OrderBy(pi => pi.SortOrder)
            .Select(pi => new PostImageDTO
            {
                Id = pi.Id,
                ImageUrl = pi.ImageUrl,
                SortOrder = pi.SortOrder
            })
            .ToList()
        });

        return await PaginatedResult<PostResponseDTO>.CreateAsync(query, page, pageSize);
    }

    public async Task<PostResponseDTO> GetPostDetailByPostId(int postId, int currentUserId)
    {
        var post = await _postRepository.GetPostDetailByPostIdAsync(postId, currentUserId);
        if (post == null)
        {
            throw new UnauthorizedAccessException("Bạn không có quyền chỉnh sửa bài viết này");
        }
        return new PostResponseDTO
        {
            Id = post.Id,
            UserId = post.UserId,
            Content = post.Content,
            LikesCount = post.LikeCount,
            CommentsCount = post.CommentCount,
            SharesCount = post.ShareCount,
            CreatedAt = post.CreatedAt,

            User = new UserDTO
            {
                Id = post.User.Id,
                UserName = post.User.UserName ?? string.Empty,
                AvatarUrl = post.User.AvatarUrl,
                FullName = post.User.FullName,
            },
            Images = post.PostImages
            .OrderBy(pi => pi.SortOrder)
            .Select(pi => new PostImageDTO
            {
                Id = pi.Id,
                ImageUrl = pi.ImageUrl,
                SortOrder = pi.SortOrder
            })
            .ToList()
        };
    }

    public async Task<PostResponseDTO> UpdatePostAsync(int postId, int currentUserId, UpdatePostRequestDTO request)
    {
        await _unitOfWork.BeginTransactionAsync();

        try
        {
            var post = await _postRepository.GetPostAndImagesByPostId(postId);

            if (post == null)
            {
                throw new Exception("Bài viết không tồn tại.");
            }

            if (post.UserId != currentUserId)
            {
                throw new UnauthorizedAccessException("Bạn không có quyền chỉnh sửa bài viết này.");
            }

            post.UpdatedAt = DateTime.UtcNow;

            var oldContent = post.Content ?? "";
            if (request.Content != null && request.Content != oldContent)
            {
                post.Content = request.Content;
                await _hashtagService.UpdateHashtagAsync(post.Id, oldContent, request.Content, post.CreatedAt);
            }

            if (request.RemovedImageIds != null && request.RemovedImageIds.Any())
            {
                var imagesToRemove = post.PostImages
                .Where(img => request.RemovedImageIds.Contains(img.Id))
                .ToList();

                if (imagesToRemove.Any())
                {
                    _postImageRepository.RemoveRange(imagesToRemove);

                    var deleteTasks = imagesToRemove.Select(img => _mediaService.DeleteFileAsync(img.ImageUrl));
                    await Task.WhenAll(deleteTasks);

                    foreach (var img in imagesToRemove)
                    {
                        post.PostImages.Remove(img);
                    }
                }

            }
            if (request.NewImages?.Any() == true)
            {
                var validImages = request.NewImages.Where(f => f.Length > 0).ToList();

                if (validImages.Any(f => !AllowedImageTypes.Contains(f.ContentType)))
                {
                    throw new BadRequestException("File không hợp lệ (chỉ chấp nhận jpg, png, webp, gif).");
                }

                int currentMaxSortOrder = post.PostImages.Any() ? post.PostImages.Max(img => img.SortOrder) : 0;

                var uploadTasks = validImages.Select(async (file, index) =>
                {
                    var imageUrl = await _mediaService.UploadFileAsync(file, "posts");

                    return new PostImage
                    {
                        PostId = post.Id,
                        ImageUrl = imageUrl,
                        SortOrder = currentMaxSortOrder + index + 1
                    };
                });

                PostImage[] newPostImages = await Task.WhenAll(uploadTasks);

                if (newPostImages.Any())
                {
                    await _postImageRepository.AddRangeAsync(newPostImages);

                    foreach (var img in newPostImages)
                    {
                        if (!post.PostImages.Contains(img))
                            post.PostImages.Add(img);
                    }
                }
            }
            _postRepository.Update(post);
            await _unitOfWork.SaveChangesAsync();
            await _unitOfWork.CommitTransactionAsync();

            return MapToResponseDTO(post);
        }
        catch (Exception)
        {
            await _unitOfWork.RollbackTransactionAsync();
            throw;
        }
    }

    public async Task<PaginatedResult<PostResponseDTO>> GetUserLikedPostsAsync(int targetUserId, int currentUserId, int page, int pageSize)
    {
        var query = _likeRepository.GetLikedPostsByUserQueryable(targetUserId);
        var paginated = await PaginatedResult<Post>.CreateAsync(query, page, pageSize);

        var likedPostIds = await _likeRepository.GetLikePostIdsByUserIdAsync(currentUserId);

        return paginated.Map(p => new PostResponseDTO
        {
            Id = p.Id,
            UserId = p.UserId,
            Content = p.Content,
            LikesCount = p.LikeCount,
            CommentsCount = p.CommentCount,
            SharesCount = p.ShareCount,
            CreatedAt = p.CreatedAt,
            IsLiked = likedPostIds.Contains(p.Id),
            User = new UserDTO
            {
                Id = p.User.Id,
                UserName = p.User.UserName ?? string.Empty,
                AvatarUrl = p.User.AvatarUrl,
                FullName = p.User.FullName,
                CreatedAt = p.User.CreatedAt
            },
            Images = p.PostImages
                .OrderBy(pi => pi.SortOrder)
                .Select(pi => new PostImageDTO { Id = pi.Id, ImageUrl = pi.ImageUrl, SortOrder = pi.SortOrder })
                .ToList()
        });
    }

    public async Task<PaginatedResult<PostResponseDTO>> GetUserPostsAsync(int targetUserId, int currentUserId, int page, int pageSize)
    {
        var query = _postRepository.GetPostsByUserIdQueryable(targetUserId);
        var paginatedPosts = await PaginatedResult<Post>.CreateAsync(query, page, pageSize);
        var likedPostIds = await _likeRepository.GetLikePostIdsByUserIdAsync(currentUserId);
        return paginatedPosts.Map(p => new PostResponseDTO
        {
            Id = p.Id,
            UserId = p.UserId,
            Content = p.Content,
            LikesCount = p.LikeCount,
            CommentsCount = p.CommentCount,
            SharesCount = p.ShareCount,
            CreatedAt = p.CreatedAt,
            IsLiked = likedPostIds.Contains(p.Id),
            User = new UserDTO
            {
                Id = p.User.Id,
                UserName = p.User.UserName ?? string.Empty,
                AvatarUrl = p.User.AvatarUrl,
                FullName = p.User.FullName,
                CreatedAt = p.User.CreatedAt
            },
            Images = p.PostImages
                .OrderBy(pi => pi.SortOrder)
                .Select(pi => new PostImageDTO
                {
                    Id = pi.Id,
                    ImageUrl = pi.ImageUrl,
                    SortOrder = pi.SortOrder
                })
                .ToList()
        });
    }

    public async Task<PaginatedResult<NewsFeedItemDTO>> GetNewsFeedAsync(int currentId, int pageNumber, int pageSize)
    {
        var postsQuery = _postRepository.GetBaseQuery()
        .Where(p => !p.IsDeleted)
        .Select(p => new NewsFeedItemDTO
        {
            FeedType = "POST",
            FeedCreatedAt = p.CreatedAt,
            ShareId = null,
            ShareCaption = null,
            Sharer = null,

            Post = new PostResponseDTO
            {
                Id = p.Id,
                Content = p.Content,
                LikesCount = p.LikeCount,
                CommentsCount = p.CommentCount,
                SharesCount = p.ShareCount,
                CreatedAt = p.CreatedAt,
                User = new UserDTO
                {
                    UserName = p.User.UserName ?? string.Empty,
                    AvatarUrl = p.User.AvatarUrl,
                    FullName = p.User.FullName,
                    CreatedAt = p.User.CreatedAt
                },
                Images = p.PostImages
                    .OrderBy(pi => pi.SortOrder)
                    .Select(pi => new PostImageDTO
                    {
                        Id = pi.Id,
                        ImageUrl = pi.ImageUrl,
                        SortOrder = pi.SortOrder
                    }).ToList()
            }
        });
        var sharesQuery = _sharePostRepository.GetBaseQuery()
        .Where(s => !s.Post.IsDeleted)
        .Select(s => new NewsFeedItemDTO
        {
            FeedType = "SHARE",
            FeedCreatedAt = s.CreatedAt,
            ShareId = s.Id,
            ShareCaption = s.Caption,
            Sharer = new UserDTO
            {
                UserName = s.User.UserName ?? string.Empty,
                AvatarUrl = s.User.AvatarUrl,
                FullName = s.User.FullName,
                CreatedAt = s.User.CreatedAt
            },

            Post = new PostResponseDTO
            {
                Id = s.Post.Id,
                UserId = s.Post.UserId,
                Content = s.Post.Content,
                LikesCount = s.Post.LikeCount,
                CommentsCount = s.Post.CommentCount,
                SharesCount = s.Post.ShareCount,
                CreatedAt = s.Post.CreatedAt,

                User = new UserDTO
                {
                    UserName = s.Post.User.UserName ?? string.Empty,
                    AvatarUrl = s.Post.User.AvatarUrl,
                    FullName = s.Post.User.FullName,
                    CreatedAt = s.Post.User.CreatedAt
                },
                Images = s.Post.PostImages
                    .OrderBy(pi => pi.SortOrder)
                    .Select(pi => new PostImageDTO
                    {
                        Id = pi.Id,
                        ImageUrl = pi.ImageUrl,
                        SortOrder = pi.SortOrder
                    }).ToList()
            }
        });

        var combinedQuery = postsQuery.Concat(sharesQuery)
        .OrderByDescending(f => f.FeedCreatedAt);

        var paginatedFeed = await PaginatedResult<NewsFeedItemDTO>.CreateAsync(combinedQuery, pageNumber, pageSize);
        var likedPostIds = await _likeRepository.GetLikePostIdsByUserIdAsync(currentId);
        foreach (var item in paginatedFeed.Data)
        {
            item.Post.IsLiked = likedPostIds.Contains(item.Post.Id);
        }
        return paginatedFeed;
    }

    private static PostResponseDTO MapToResponseDTO(Post post)
    {
        return new PostResponseDTO
        {
            Id = post.Id,
            UserId = post.UserId,
            Content = post.Content,
            LikesCount = post.LikeCount,
            CommentsCount = post.CommentCount,
            SharesCount = post.ShareCount,
            CreatedAt = post.CreatedAt,
            Images = post.PostImages?.Select(img => new PostImageDTO
            {
                Id = img.Id,
                ImageUrl = img.ImageUrl,
                SortOrder = img.SortOrder
            }).OrderBy(img => img.SortOrder).ToList() ?? new List<PostImageDTO>()
        };
    }
}
