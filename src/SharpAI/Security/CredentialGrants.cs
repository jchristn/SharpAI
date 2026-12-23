namespace SharpAI.Security
{
    using System;
    using System.Collections.Generic;
    using System.Linq;

    /// <summary>
    /// Helpers for credential scope assignments. Thread safe; stateless.
    /// </summary>
    public static class CredentialGrants
    {
        /// <summary>
        /// True when an assignment grants every operation on every resource type across its tenant
        /// (resource type <c>All</c>, permission <c>All</c>, tenant scope, no specific resource). A credential holding
        /// such a grant acts with its owner's administrator rights.
        /// </summary>
        /// <param name="assignment">Assignment to inspect; null returns false.</param>
        /// <returns>True for a full-access grant.</returns>
        public static bool IsFullAccess(CredentialScopeAssignment assignment)
        {
            if (assignment == null) return false;
            if (assignment.ResourceScope != ResourceScopeEnum.Tenant || !String.IsNullOrEmpty(assignment.ResourceGuid)) return false;
            bool allResources = assignment.ResourceTypes != null
                && assignment.ResourceTypes.Any(item => String.Equals(item, ResourceTypes.All, StringComparison.OrdinalIgnoreCase));
            bool allOperations = assignment.Permissions != null
                && assignment.Permissions.Any(item => String.Equals(item, OperationTypeEnum.All.ToString(), StringComparison.OrdinalIgnoreCase));
            return allResources && allOperations;
        }

        /// <summary>
        /// Build a tenant-wide full-access grant (resource type <c>All</c>, permission <c>All</c>) for a credential.
        /// </summary>
        /// <param name="assignmentGuid">Assignment identifier; must not be null or empty.</param>
        /// <param name="credentialGuid">Credential identifier; must not be null or empty.</param>
        /// <param name="tenantGuid">Tenant identifier; must not be null or empty.</param>
        /// <returns>New assignment, not yet stored.</returns>
        /// <exception cref="ArgumentNullException">Thrown when an identifier is null or empty.</exception>
        public static CredentialScopeAssignment CreateFullAccess(string assignmentGuid, string credentialGuid, string tenantGuid)
        {
            if (String.IsNullOrEmpty(assignmentGuid)) throw new ArgumentNullException(nameof(assignmentGuid));
            if (String.IsNullOrEmpty(credentialGuid)) throw new ArgumentNullException(nameof(credentialGuid));
            if (String.IsNullOrEmpty(tenantGuid)) throw new ArgumentNullException(nameof(tenantGuid));
            return new CredentialScopeAssignment
            {
                Guid = assignmentGuid,
                CredentialGuid = credentialGuid,
                TenantGuid = tenantGuid,
                ResourceScope = ResourceScopeEnum.Tenant,
                Permissions = new List<string> { OperationTypeEnum.All.ToString() },
                ResourceTypes = new List<string> { ResourceTypes.All }
            };
        }

        /// <summary>
        /// True when an assignment is exactly the grant releases before 4.1.0 gave the bootstrap bearer token:
        /// Read and Execute on Model and Inference, tenant-wide. Used to upgrade that unmodified grant to full access.
        /// </summary>
        /// <param name="assignment">Assignment to inspect; null returns false.</param>
        /// <returns>True for the unmodified legacy bootstrap grant.</returns>
        public static bool IsLegacyBootstrapGrant(CredentialScopeAssignment assignment)
        {
            if (assignment == null) return false;
            if (assignment.ResourceScope != ResourceScopeEnum.Tenant || !String.IsNullOrEmpty(assignment.ResourceGuid)) return false;
            HashSet<string> permissions = new HashSet<string>(assignment.Permissions ?? new List<string>(), StringComparer.OrdinalIgnoreCase);
            HashSet<string> resources = new HashSet<string>(assignment.ResourceTypes ?? new List<string>(), StringComparer.OrdinalIgnoreCase);
            return permissions.SetEquals(new[] { "Read", "Execute" }) && resources.SetEquals(new[] { ResourceTypes.Model, ResourceTypes.Inference });
        }

        /// <summary>
        /// True when any of the assignments is a full-access grant (see <see cref="IsFullAccess"/>).
        /// </summary>
        /// <param name="assignments">Assignments; null returns false.</param>
        /// <returns>True when at least one assignment grants full access.</returns>
        public static bool AnyFullAccess(IEnumerable<CredentialScopeAssignment> assignments)
        {
            if (assignments == null) return false;
            return assignments.Any(IsFullAccess);
        }
    }
}
