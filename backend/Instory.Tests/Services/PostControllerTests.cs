using FluentAssertions;
using Instory.API.Controllers;
using Microsoft.AspNetCore.Authorization;

namespace Instory.Tests.Services;

public class PostControllerTests
{
    [Fact]
    public void PostController_RequiresLogin()
    {
        typeof(PostController).Should().BeDecoratedWith<AuthorizeAttribute>();
    }
}
