using System.Security.Claims;
using FluentAssertions;
using Instory.API.Controllers;
using Instory.API.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Moq;

namespace Instory.Tests.Services;

public class CommentsControllerTests
{
    private readonly Mock<ICommentService> _serviceMock = new();
    private readonly CommentsController _sut;

    public CommentsControllerTests()
    {
        var user = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "7")], "test"));
        _sut = new CommentsController(_serviceMock.Object)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = user } }
        };
    }

    [Fact]
    public async Task AddComment_ReturnsBadRequest_WhenPostRejectsComment()
    {
        _serviceMock.Setup(s => s.AddCommentAsync(7, 100, It.IsAny<CreateCommentRequestDTO>()))
            .ReturnsAsync((CommentResponseDTO?)null);

        var result = await _sut.AddComment(100, new CreateCommentRequestDTO { Content = "hi" });

        result.Should().BeOfType<BadRequestObjectResult>();
    }

    [Fact]
    public async Task AddComment_ReturnsBadRequest_WhenContentIsBlank()
    {
        var result = await _sut.AddComment(100, new CreateCommentRequestDTO { Content = "  " });

        result.Should().BeOfType<BadRequestObjectResult>();
        _serviceMock.Verify(s => s.AddCommentAsync(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CreateCommentRequestDTO>()), Times.Never);
    }
}
