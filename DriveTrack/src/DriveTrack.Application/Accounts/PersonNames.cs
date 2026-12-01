namespace DriveTrack.Application.Accounts;

// The EF projections in Infrastructure repeat this expression (AccountNames) because a method
// call cannot be translated to SQL; keep the two in step.
public static class PersonNames
{
    public static string Display(string firstName, string lastName) =>
        (firstName + " " + lastName).Trim();
}
