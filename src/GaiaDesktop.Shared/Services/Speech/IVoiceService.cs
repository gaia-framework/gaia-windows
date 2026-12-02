using Gaia.Sdk.Contracts.Dto;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace GaiaDesktop.Shared.Services.Speech
{
    public interface IVoiceService
    {
        Task<GetVoicesResponseDto?> GetVoicesAsync();
        Task<bool> CloneVoiceAsync(CloneVoiceParamsDto parameters);
    }
}
