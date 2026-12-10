using HomeServicesPortal.Helpers;
using Xunit;

namespace HomeServicesPortal.Tests;

public class PublicNavActiveTests
{
    [Theory]
    [InlineData("/", "/", "active")]
    [InlineData("/", "/home", "active")]
    [InlineData("/", "/home/index", "active")]
    [InlineData("/home", "/", "active")]
    [InlineData("/home/index", "/", "active")]
    [InlineData("/", "/#services", "")]
    [InlineData("/", "/#providers", "")]
    [InlineData("/", "/#how-it-works", "")]
    [InlineData("/", "/#contact", "")]
    [InlineData("/", "#services", "")]
    [InlineData("/", "/about", "")]
    [InlineData("/", "/Home/DownloadApp", "")]
    [InlineData("/", "https://www.sahulatghartak.com/#services", "")]
    [InlineData("/about", "/about", "active")]
    [InlineData("/about/", "/about/", "active")]
    [InlineData("/about", "/about?ref=nav", "active")]
    [InlineData("/about", "https://www.sahulatghartak.com/about", "active")]
    [InlineData("/about", "/", "")]
    [InlineData("/about", "/#services", "")]
    [InlineData("/about/team", "/about", "active")]
    [InlineData("/home/downloadapp", "/Home/DownloadApp", "active")]
    [InlineData("/home/downloadapp", "/", "")]
    [InlineData("/home/downloadapp", "/#contact", "")]
    [InlineData("/home-maintenance", "/", "")]
    [InlineData("/home-maintenance", "/home", "")]
    [InlineData("/home-maintenance", "/home-maintenance", "active")]
    [InlineData("/", "", "")]
    [InlineData("/", "   ", "")]
    public void Class_matches_the_original_hardcoded_nav(string current, string href, string expected)
    {
        Assert.Equal(expected, PublicNavActive.Class(current, href));
    }
}
