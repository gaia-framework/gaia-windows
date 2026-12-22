using System.Collections.Generic;
using System.Linq;

namespace GaiaDesktop.Shared.ViewModels
{
    public sealed record IntegrationCapabilityGroup(string Label, IReadOnlyList<GoogleCapabilityViewModel> Capabilities)
    {
        public static IReadOnlyList<IntegrationCapabilityGroup> Create(IEnumerable<GoogleCapabilityViewModel> capabilities)
        {
            return capabilities
                .GroupBy(capability => ServiceLabel(capability.Id))
                .Select(group => new IntegrationCapabilityGroup(group.Key, group.ToList()))
                .ToList();
        }

        private static string ServiceLabel(string capabilityId)
        {
            return capabilityId.Split('.')[0] switch
            {
                "gmail" => "Gmail",
                "drive" => "Google Drive",
                "outlook" => "Outlook",
                "onedrive" => "OneDrive",
                "contacts" => "Contacts",
                "calendar" => "Calendar",
                _ => "Other access"
            };
        }
    }
}
