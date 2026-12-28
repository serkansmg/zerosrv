using Microsoft.AspNetCore.Identity;

namespace ZeroSrv.Web.Components.Account;

public static class AccountErrors
{
    /// <summary>Resource key for the first error of a failed Identity operation.</summary>
    public static string Key(IdentityResult result) => result.Errors.First().Code switch
    {
        nameof(IdentityErrorDescriber.PasswordTooShort) => "PasswordTooShort",
        nameof(IdentityErrorDescriber.PasswordMismatch) => "CurrentPasswordWrong",
        nameof(IdentityErrorDescriber.InvalidUserName) => "UserNameInvalid",
        nameof(IdentityErrorDescriber.DuplicateUserName) => "UserNameTaken",
        _ => "UnexpectedText"
    };
}
