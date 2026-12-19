using Microsoft.AspNetCore.Mvc;
using Instory.API.DTOs;
using Instory.API.Services;
using Microsoft.AspNetCore.Authorization;

namespace Instory.API.Controllers;

[ApiController]
[Route("api/v1/posts/{postId}/comments")]
public class CommentsController : ControllerBase
{
    private readonly ICommentService _commentService;

    public CommentsController(ICommentService commentService)
    {
        _commentService = commentService;
    }

    [HttpGet]
    public async Task<IActionResult> GetComments(
        int postId,
        [FromQuery] int pageNumber = 1,
        [FromQuery] int pageSize = 10)
    {
        if (pageNumber < 1 || pageSize < 1)
        {
            return BadRequest("Page và PageSize phải lớn hơn 0.");
        }

        var result = await _commentService.GetCommentsAsync(postId, pageNumber, pageSize);

        return Ok(result);
    }

    [Authorize]
    [HttpPost]
    public async Task<IActionResult> AddComment(int postId, [FromBody] CreateCommentRequestDTO dto)
    {
        var userId = User.GetUserId();

        var request = new CreateCommentRequestDTO
        {
            Content = dto.Content
        };

        if (string.IsNullOrWhiteSpace(dto.Content))
        {
            return BadRequest(new ServiceResponse<string>
            {
                Success = false,
                Message = "Nội dung bình luận không được để trống."
            });
        }

        var result = await _commentService.AddCommentAsync(userId, postId, request);

        if (result == null)
        {
            return BadRequest(new ServiceResponse<string>
            {
                Success = false,
                Message = "Bài viết không tồn tại hoặc không cho phép bình luận."
            });
        }

        return Ok(new ServiceResponse<CommentResponseDTO>
        {
            Success = true,
            Data = result,
            Message = "Bình luận thành công"
        });
    }

    [Authorize]
    [HttpDelete("{commentId}")]
    public async Task<IActionResult> DeleteComment(int commentId)
    {
        var userId = User.GetUserId();

        var result = await _commentService.DeleteCommentAsync(commentId, userId);

        if (!result)
        {
            return BadRequest(new ServiceResponse<string>
            {
                Success = false,
                Message = "Không thể xóa bình luận. Bạn không có quyền hoặc bình luận không tồn tại."
            });
        }

        return Ok(new ServiceResponse<string>
        {
            Success = true,
            Message = "Đã xóa bình luận"
        });
    }
}