using FeatureTracker.Api.Data;

namespace FeatureTracker.Api.Tests.Unit;

// AppDbContext.ToSnakeCase: the names Identity chooses itself, converted to
// decision C's snake_case. It runs over every table and index name in the
// model, so it must also leave names that are already snake_case alone.
public class SnakeCaseTests
{
    [Theory]
    [InlineData("AspNetUsers", "asp_net_users")]        // Identity's table names
    [InlineData("AspNetUserTokens", "asp_net_user_tokens")]
    [InlineData("EmailIndex", "email_index")]           // Identity's index names
    [InlineData("UserNameIndex", "user_name_index")]
    [InlineData("HTMLParser", "html_parser")]           // a run of capitals
    [InlineData("Version2Table", "version2_table")]     // a digit before a capital
    [InlineData("asp_net_users", "asp_net_users")]      // already snake_case: unchanged
    [InlineData("ix_feature_request_status", "ix_feature_request_status")]
    public void Converts_names_to_snake_case(string name, string expected)
    {
        Assert.Equal(expected, AppDbContext.ToSnakeCase(name));
    }
}
