using System;

namespace Gaia.Sdk.Contracts.Services.Common
{
    public interface ILoggerService
    {
        void Debug(string message);
        void Info(string message);
        void Warn(string message);
        [System.Diagnostics.CodeAnalysis.SuppressMessage("Naming", "CA1716", Justification = "Preserve the existing logging contract for desktop hosts.")]
        void Error(string message);
        [System.Diagnostics.CodeAnalysis.SuppressMessage("Naming", "CA1716", Justification = "Preserve the existing logging contract for desktop hosts.")]
        void Error(Exception ex, string message);
        void Fatal(string message);
        void Fatal(Exception ex, string message);
    }
}