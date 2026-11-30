using Microsoft.AspNetCore.Http;

namespace Ecommerce_Backend.Application.DTOs.Product
{
    public sealed class UploadProductImageRequest
    {
        public IFormFile? File { get; init; }
    }
}
