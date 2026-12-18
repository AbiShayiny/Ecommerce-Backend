using Ecommerce_Backend.Application.DTOs.Chatbot;
using FluentValidation;

namespace Ecommerce_Backend.Application.Validators.Chatbot;

public sealed class AssistantMessageRequestValidator : AbstractValidator<AssistantMessageRequest>
{
    public AssistantMessageRequestValidator()
    {
        RuleFor(request => request.Message)
            .NotEmpty()
            .MaximumLength(2000)
            .Must(message => message is null || message.Trim().Length > 0)
            .WithMessage("Message cannot be blank.");
    }
}
