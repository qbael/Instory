using FluentAssertions;
using Instory.API.DTOs;
using Instory.API.Helpers;
using Instory.API.Models;
using Instory.API.Repositories;
using Instory.API.Services;
using Microsoft.AspNetCore.Http;
using Moq;

namespace Instory.Tests.Services;

public class PostServiceTests
{
    private readonly Mock<IPostRepository> _postRepoMock = new();
    private readonly Mock<IPostImageRepository> _postImageRepoMock = new();
    private readonly Mock<ILikeRepository> _likeRepoMock = new();
    private readonly Mock<IMediaService> _mediaServiceMock = new();
    private readonly Mock<IUnitOfWork> _unitOfWorkMock = new();
    private readonly Mock<IHashtagService> _hashtagServiceMock = new();
    private readonly Mock<ISharePostRepository> _sharePostRepoMock = new();
    private readonly Mock<INotificationService> _notificationMock = new();
    private readonly PostService _sut;

    public PostServiceTests()
    {
        _sut = new PostService(
            _postRepoMock.Object,
            _postImageRepoMock.Object,
            _likeRepoMock.Object,
            _mediaServiceMock.Object,
            _unitOfWorkMock.Object,
            _hashtagServiceMock.Object,
            _sharePostRepoMock.Object,
            _notificationMock.Object);
    }

    [Fact]
    public async Task GetPostByIdAsync_ReturnsNull_WhenPostDoesNotExist()
    {
        _postRepoMock.Setup(r => r.GetByIdAsync(99)).ReturnsAsync((Post?)null);

        var result = await _sut.GetPostByIdAsync(99);

        result.Should().BeNull();
    }

    [Fact]
    public async Task GetPostByIdAsync_ReturnsMappedDto_WhenPostExists()
    {
        var post = new Post
        {
            Id = 10,
            UserId = 1,
            Content = "hello",
            LikeCount = 3,
            CommentCount = 2,
            ShareCount = 1,
            PostImages = new List<PostImage>()
        };
        _postRepoMock.Setup(r => r.GetByIdAsync(10)).ReturnsAsync(post);

        var result = await _sut.GetPostByIdAsync(10);

        result.Should().NotBeNull();
        result!.Id.Should().Be(10);
        result.Content.Should().Be("hello");
        result.LikesCount.Should().Be(3);
        result.CommentsCount.Should().Be(2);
        result.SharesCount.Should().Be(1);
    }

    [Fact]
    public async Task DeletePostAsync_ReturnsFalse_WhenPostDoesNotExist()
    {
        _postRepoMock.Setup(r => r.GetByIdAsync(99)).ReturnsAsync((Post?)null);

        var result = await _sut.DeletePostAsync(1, 99);

        result.Should().BeFalse();
        _postRepoMock.Verify(r => r.SaveChangesAsync(), Times.Never);
    }

    [Fact]
    public async Task DeletePostAsync_ReturnsFalse_WhenUserIsNotOwner()
    {
        var post = new Post { Id = 10, UserId = 5 };
        _postRepoMock.Setup(r => r.GetByIdAsync(10)).ReturnsAsync(post);

        var result = await _sut.DeletePostAsync(99, 10);

        result.Should().BeFalse();
        post.IsDeleted.Should().BeFalse();
        _postRepoMock.Verify(r => r.SaveChangesAsync(), Times.Never);
    }

    [Fact]
    public async Task DeletePostAsync_SoftDeletes_WhenUserIsOwner()
    {
        var post = new Post { Id = 10, UserId = 5, IsDeleted = false };
        _postRepoMock.Setup(r => r.GetByIdAsync(10)).ReturnsAsync(post);

        var result = await _sut.DeletePostAsync(5, 10);

        result.Should().BeTrue();
        post.IsDeleted.Should().BeTrue();
        post.DeletedAt.Should().NotBeNull();
        _postRepoMock.Verify(r => r.SaveChangesAsync(), Times.Once);
    }

    [Fact]
    public async Task GetPostDetailByPostId_Throws_UnauthorizedAccess_WhenRepoReturnsNull()
    {
        _postRepoMock.Setup(r => r.GetPostDetailByPostIdAsync(10, 1)).ReturnsAsync((Post?)null);

        var act = async () => await _sut.GetPostDetailByPostId(10, 1);

        await act.Should().ThrowAsync<UnauthorizedAccessException>();
    }

    [Fact]
    public async Task GetPostDetailByPostId_ReturnsDto_WhenPostExists()
    {
        var post = new Post
        {
            Id = 10,
            UserId = 1,
            Content = "ok",
            CreatedAt = DateTime.UtcNow,
            User = new User { Id = 1, UserName = "u1", FullName = "User 1" },
            PostImages = new List<PostImage>
            {
                new() { Id = 1, ImageUrl = "url1", SortOrder = 1 }
            }
        };
        _postRepoMock.Setup(r => r.GetPostDetailByPostIdAsync(10, 1)).ReturnsAsync(post);

        var result = await _sut.GetPostDetailByPostId(10, 1);

        result.Should().NotBeNull();
        result.Id.Should().Be(10);
        result.UserId.Should().Be(1);
        result.User.Id.Should().Be(1);
        result.User!.UserName.Should().Be("u1");
        result.Images.Should().HaveCount(1);
    }

    [Fact]
    public async Task CreatePostAsync_ReturnsIdsAssignedWhenPostAndImagesAreSaved()
    {
        Post? savedPost = null;
        List<PostImage> savedImages = [];
        _postRepoMock.Setup(repo => repo.AddAsync(It.IsAny<Post>()))
            .Callback<Post>(post => savedPost = post).Returns(Task.CompletedTask);
        _unitOfWorkMock.Setup(unit => unit.SaveChangesAsync())
            .Callback(() => savedPost!.Id = 42).ReturnsAsync(1);
        _postImageRepoMock.Setup(repo => repo.AddRangeAsync(It.IsAny<IEnumerable<PostImage>>()))
            .Callback<IEnumerable<PostImage>>(images => savedImages = images.ToList()).Returns(Task.CompletedTask);
        _postRepoMock.Setup(repo => repo.SaveChangesAsync())
            .Callback(() => { for (var i = 0; i < savedImages.Count; i++) savedImages[i].Id = 100 + i; })
            .Returns(Task.CompletedTask);
        var sendOrder = new List<string>();
        _unitOfWorkMock.Setup(unit => unit.CommitTransactionAsync()).Callback(() => sendOrder.Add("commit")).Returns(Task.CompletedTask);
        _notificationMock.Setup(notification => notification.BroadcastNewPostAsync(42, 7)).Callback(() => sendOrder.Add("broadcast")).Returns(Task.CompletedTask);
        using var stream = new MemoryStream([1]);
        var file = new FormFile(stream, 0, 1, "image", "photo.jpg") { Headers = new HeaderDictionary(), ContentType = "image/jpeg" };
        _mediaServiceMock.Setup(media => media.UploadFileAsync(file, "posts")).ReturnsAsync("https://cdn.example.com/posts/photo.jpg");

        var result = await _sut.CreatePostAsync(7, new CreatePostRequestDTO { Content = "hello", Images = [file] });

        result.Id.Should().Be(42);
        result.UserId.Should().Be(7);
        result.Images.Should().ContainSingle(image => image.Id == 100 && image.SortOrder == 1);
        _notificationMock.Verify(n => n.BroadcastNewPostAsync(42, 7), Times.Once);
        sendOrder.Should().Equal("commit", "broadcast");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    public async Task CreatePostAsync_ThrowsBadRequest_WhenNoContentAndNoImages(string? content)
    {
        var act = async () => await _sut.CreatePostAsync(7, new CreatePostRequestDTO { Content = content });

        await act.Should().ThrowAsync<Instory.API.Exceptions.BadRequestException>();
        _unitOfWorkMock.Verify(u => u.BeginTransactionAsync(), Times.Never);
    }

    [Fact]
    public async Task CreatePostAsync_ThrowsBadRequest_WhenImageTypeIsNotAllowed()
    {
        using var stream = new MemoryStream([1]);
        var file = new FormFile(stream, 0, 1, "image", "doc.pdf") { Headers = new HeaderDictionary(), ContentType = "application/pdf" };

        var act = async () => await _sut.CreatePostAsync(7, new CreatePostRequestDTO { Content = "hi", Images = [file] });

        await act.Should().ThrowAsync<Instory.API.Exceptions.BadRequestException>();
        _mediaServiceMock.Verify(m => m.UploadFileAsync(It.IsAny<IFormFile>(), It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task UpdatePostAsync_RollsBack_AndThrows_WhenUserIsNotOwner()
    {
        var post = new Post { Id = 10, UserId = 5, PostImages = new List<PostImage>() };
        _postRepoMock.Setup(r => r.GetPostAndImagesByPostId(10)).ReturnsAsync(post);

        var act = async () => await _sut.UpdatePostAsync(10, 99, new UpdatePostRequestDTO { Content = "x" });

        await act.Should().ThrowAsync<UnauthorizedAccessException>();
        _unitOfWorkMock.Verify(u => u.RollbackTransactionAsync(), Times.Once);
        _unitOfWorkMock.Verify(u => u.CommitTransactionAsync(), Times.Never);
    }
}
