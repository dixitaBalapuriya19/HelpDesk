using HelpDesk.API.DTOs.Approvals;
using HelpDesk.API.DTOs.Auth;
using HelpDesk.API.DTOs.Tickets;
using HelpDesk.API.Models.Enums;
using HelpDesk.API.Validators;

namespace HelpDesk.Tests;

public sealed class FluentValidationTests
{
    [Fact]
    public void LoginRequestValidator_RejectsInvalidEmailAndEmptyPassword()
    {
        var validator = new LoginRequestValidator();
        var result = validator.Validate(new LoginRequestDto { Email = "not-an-email", Password = "" });

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.PropertyName == nameof(LoginRequestDto.Email));
        Assert.Contains(result.Errors, e => e.PropertyName == nameof(LoginRequestDto.Password));
    }

    [Fact]
    public void CreateTicketRequestValidator_RejectsEmptyGuidAndBlankFields()
    {
        var validator = new CreateTicketRequestValidator();
        var result = validator.Validate(new CreateTicketRequestDto
        {
            Title = "",
            Description = "",
            SubCategoryId = Guid.Empty
        });

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.PropertyName == nameof(CreateTicketRequestDto.Title));
        Assert.Contains(result.Errors, e => e.PropertyName == nameof(CreateTicketRequestDto.Description));
        Assert.Contains(result.Errors, e => e.PropertyName == nameof(CreateTicketRequestDto.SubCategoryId));
    }

    [Fact]
    public void UpdateTicketPriorityRequestValidator_RequiresReason()
    {
        var validator = new UpdateTicketPriorityRequestValidator();
        var result = validator.Validate(new UpdateTicketPriorityRequestDto
        {
            NewPriority = TicketPriority.Critical,
            Reason = "   "
        });

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.PropertyName == nameof(UpdateTicketPriorityRequestDto.Reason));
    }

    [Fact]
    public void ApprovalDecisionRequestValidator_RequiresRemarksOnRejection()
    {
        var validator = new ApprovalDecisionRequestValidator();
        var result = validator.Validate(new ApprovalDecisionRequestDto
        {
            Decision = ApprovalStatus.Rejected,
            ApprovalRemarks = "",
            ApprovedAmount = 500m
        });

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.PropertyName == nameof(ApprovalDecisionRequestDto.ApprovalRemarks));
        Assert.Contains(result.Errors, e => e.PropertyName == nameof(ApprovalDecisionRequestDto.ApprovedAmount));
    }
}
