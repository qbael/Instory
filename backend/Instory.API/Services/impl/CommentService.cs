using Instory.API.Helpers;
using Instory.API.Models;
using Instory.API.Repositories;
using Instory.API.Services;
using Instory.API.Models.Enums;
public class CommentService : ICommentService
{
    private readonly ICommentRepository _commentRepository;
    private readonly IPostRepository _postRepository;
    private readonly INotificationService _notificationService;

    public CommentService(ICommentRepository commentRepository, IPostRepository postRepository, INotificationService notificationService)
    {
        _commentRepository = commentRepository;
        _postRepository = postRepository;
        _notificationService = notificationService;
    }
    public async Task<CommentResponseDTO?> AddCommentAsync(int userId, int postId, CreateCommentRequestDTO request)
    {
        var post = await _postRepository.GetByIdAsync(postId);
        if (post == null || post.IsDeleted || !post.AllowComment)
        {
            return null;
        }

        var comment = new Comment
        {
            UserId = userId,
            PostId = postId,
            Content = request.Content,
            CreatedAt = DateTime.UtcNow
        };


        await _commentRepository.AddAsync(comment);

        post.CommentCount++;
        await _commentRepository.SaveChangesAsync();

        try
        {
            await _notificationService.CreateAndSendAsync(post.UserId, userId,
                NotificationType.PostCommented.ToString(), postId, "commented on your post");
        }
        catch { /* notification failure must not break the saved comment */ }

        return new CommentResponseDTO
        {
            Id = comment.Id,
            Content = comment.Content,
            CreatedAt = comment.CreatedAt,
        };

    }

    public async Task<bool> DeleteCommentAsync(int commentId, int userId)
    {
        var comment = await _commentRepository.GetByIdAsync(commentId);
        if (comment == null)
        {
            return false;
        }
        var post = await _postRepository.GetByIdAsync(comment.PostId);
        if (post == null) return false;

        bool isCommentOwner = comment.UserId == userId;
        bool isPostOwner = post.UserId == userId;

        if (!isCommentOwner && !isPostOwner)
        {
            return false;
        }

        _commentRepository.Remove(comment);

        post.CommentCount = Math.Max(0, post.CommentCount - 1);

        await _commentRepository.SaveChangesAsync();
        return true;
    }

    public async Task<PaginatedResult<CommentResponseDTO>> GetCommentsAsync(int postId, int page, int pageSize)
    {
        var paginatedEntities = await _commentRepository.GetCommentsByPostIdAsync(postId, page, pageSize);

        var paginatedDtos = paginatedEntities.Map(entity => new CommentResponseDTO
        {
            Id = entity.Id,
            Content = entity.Content ?? string.Empty,
            User = new UserDTO
            {
                Id = entity.User.Id,
                UserName = entity.User.UserName ?? string.Empty,
                AvatarUrl = entity.User.AvatarUrl,
                FullName = entity.User.FullName,
                CreatedAt = entity.User.CreatedAt
            },
            CreatedAt = entity.CreatedAt
        });

        return paginatedDtos;
    }
}
