namespace SharpAI.Security
{
    using System;

    using SharpAI.Database;

    /// <summary>
    /// Identity of the administrator seeded on the first start of a new installation. Thread-safe; holds no state.
    /// </summary>
    public static class DefaultAdministrator
    {
        /// <summary>Email address seeded for new installations.</summary>
        public const string Email = "admin@sharpai";

        /// <summary>Email address seeded by earlier releases. Existing accounts keep it.</summary>
        public const string LegacyEmail = "admin@sharpai.local";

        /// <summary>Initial password seeded for new installations. Change it after the first sign-in.</summary>
        public const string InitialPassword = "password";

        /// <summary>
        /// Find the seeded administrator, including one created by an earlier release. Recognizing the earlier
        /// address prevents an upgrade from adding a second administrator with the well-known initial password.
        /// </summary>
        /// <param name="database">Initialized account database.</param>
        /// <param name="tenantGuid">Tenant identifier.</param>
        /// <returns>The administrator, or null when none has been seeded.</returns>
        /// <exception cref="ArgumentNullException">The database or tenant identifier is null.</exception>
        /// <exception cref="ArgumentException">The tenant identifier is empty.</exception>
        public static User Find(DatabaseDriverBase database, string tenantGuid)
        {
            ArgumentNullException.ThrowIfNull(database);
            ArgumentException.ThrowIfNullOrEmpty(tenantGuid);
            return database.Users.GetByEmail(tenantGuid, Email) ?? database.Users.GetByEmail(tenantGuid, LegacyEmail);
        }
    }
}
