using WorkHub.Identity.Application;

namespace WorkHub.Identity.UnitTests;

public sealed class RegistrationRequestValidatorTests
{
    [Fact]
    public void Valid_registration_input_has_no_validation_errors()
    {
        var errors = RegistrationRequestValidator.Validate(
            "person@example.com",
            "WorkHub User",
            "ValidPassword!234");

        Assert.Empty(errors);
    }

    [Theory]
    [InlineData(null, "Display", "ValidPassword!234", "email")]
    [InlineData("invalid-email", "Display", "ValidPassword!234", "email")]
    [InlineData("person@example.com", "  ", "ValidPassword!234", "displayName")]
    [InlineData("person@example.com", "Display", "", "password")]
    public void Invalid_registration_input_is_reported_by_field(
        string? email,
        string? displayName,
        string? password,
        string expectedField)
    {
        var errors = RegistrationRequestValidator.Validate(email, displayName, password);

        Assert.Contains(expectedField, errors.Keys);
    }

    [Theory]
    [InlineData("ValidPassword!234", true)]
    [InlineData("short!A1", false)]
    [InlineData("alllowercasepassword1!", false)]
    [InlineData("NoDigitPassword!", false)]
    [InlineData("NoSpecialChars123Aa", false)]
    [InlineData("Aa1!Aa1!Aa1!", false)]
    public void Password_policy_accepts_only_passwords_meeting_all_requirements(string password, bool expected)
    {
        Assert.Equal(expected, IdentityPasswordPolicy.IsCompliant(password));
    }
}
