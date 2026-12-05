using Ecommerce_Backend.Application.DTOs.Product;
using FluentValidation;
using Microsoft.Net.Http.Headers;

namespace Ecommerce_Backend.Application.Validators.Product
{
    public sealed class UploadProductImageRequestValidator : AbstractValidator<UploadProductImageRequest>
    {
        private const long MaximumFileSizeBytes = 5L * 1024 * 1024;

        public UploadProductImageRequestValidator()
        {
            RuleFor(request => request.File)
                .Cascade(CascadeMode.Stop)
                .NotNull()
                .WithMessage("An image file is required.")
                .WithErrorCode("FileMissing")
                .Must(file => file!.Length > 0)
                .WithMessage("The image file must not be empty.")
                .WithErrorCode("FileEmpty")
                .Must(file => file!.Length <= MaximumFileSizeBytes)
                .WithMessage("The image file must not exceed 5 MiB.")
                .WithErrorCode("FileTooLarge")
                .Must(file => IsSupportedExtension(file!))
                .WithMessage("Only JPEG and PNG filename extensions are supported.")
                .WithErrorCode("UnsupportedImageFormat")
                .Must(file => IsSupportedContentType(file!))
                .WithMessage("Only image/jpeg and image/png media types are supported.")
                .WithErrorCode("UnsupportedImageFormat")
                .Must(file => IsMetadataConsistent(file!))
                .WithMessage("The file extension and declared media type do not match.")
                .WithErrorCode("ImageMetadataMismatch");
        }

        private static bool IsSupportedExtension(Microsoft.AspNetCore.Http.IFormFile file)
        {
            var extension = GetSafeExtension(file.FileName);
            return extension is ".jpg" or ".jpeg" or ".png";
        }

        private static bool IsSupportedContentType(Microsoft.AspNetCore.Http.IFormFile file)
        {
            if (!MediaTypeHeaderValue.TryParse(file.ContentType, out var parsed))
            {
                return false;
            }

            var mediaType = parsed.MediaType.Value ?? string.Empty;
            var mediaTypeSupported = mediaType.Equals("image/jpeg", StringComparison.OrdinalIgnoreCase) ||
                                     mediaType.Equals("image/png", StringComparison.OrdinalIgnoreCase);
            return mediaTypeSupported;
        }

        private static bool IsMetadataConsistent(Microsoft.AspNetCore.Http.IFormFile file)
        {
            if (!MediaTypeHeaderValue.TryParse(file.ContentType, out var parsed))
            {
                return false;
            }

            var extension = GetSafeExtension(file.FileName);
            var mediaType = parsed.MediaType.Value;
            return extension switch
            {
                ".jpg" or ".jpeg" => string.Equals(mediaType, "image/jpeg", StringComparison.OrdinalIgnoreCase),
                ".png" => string.Equals(mediaType, "image/png", StringComparison.OrdinalIgnoreCase),
                _ => false
            };
        }

        private static string GetSafeExtension(string? filename)
        {
            if (string.IsNullOrWhiteSpace(filename))
            {
                return string.Empty;
            }

            var leaf = filename.Replace('\\', '/');
            var lastSlash = leaf.LastIndexOf('/');
            leaf = lastSlash >= 0 ? leaf[(lastSlash + 1)..] : leaf;
            return Path.GetExtension(leaf).ToLowerInvariant();
        }
    }
}
