using System.ComponentModel.DataAnnotations;
using Ecommerce_Backend.Domain.Entities.Bidding;

namespace Ecommerce_Backend.Application.Validators.Bidding;

[AttributeUsage(AttributeTargets.Property)]
public sealed class BiddingBudgetAttribute() : ValidationAttribute(
    "A budget must be positive and fit the catalogue's decimal(18,2) precision.")
{
    public override bool IsValid(object? value) => value is null ||
        value is decimal amount && amount > 0 && amount <= BiddingRequest.MaximumBudget &&
        decimal.Round(amount, 2) == amount;
}
