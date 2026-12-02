using System;
using GaiaDesktop.Shared.Enums;

namespace GaiaDesktop.Shared.Services.Common.Navigation
{
    public interface IPageTypeResolver
    {
        Type GetPageType(NavigationPageKeys pageKey);
    }
}