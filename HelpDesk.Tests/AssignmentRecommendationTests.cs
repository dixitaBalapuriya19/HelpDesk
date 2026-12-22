using System.Net;
using System.Text;
using System.Text.Json;
using HelpDesk.API.Constants;
using HelpDesk.API.Controllers;
using HelpDesk.API.Data;
using HelpDesk.API.DTOs.Ai;
using HelpDesk.API.Models;
using HelpDesk.API.Models.Enums;
using HelpDesk.API.Options;
using HelpDesk.API.Services;
using HelpDesk.API.Services.Helpers;
using HelpDesk.API.Services.Interfaces;
using HelpDesk.Tests.TestHelpers;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;

namespace HelpDesk.Tests;

public sealed class AssignmentRecommendationTests
{
    private static readonly IOptions<AiOptions> EnabledAiOptions = Options.Create(new AiOptions
    {
        Enabled = true,
        ApiKey = "test-key",
        BaseUrl = "https://api.example.com/v1",
        Model = "gemini-test",
        TimeoutMs = 15000,
        MaxRetries = 0
    });

    [Fact]
    public async Task RecommendAsync_EnforcesEligibilityAndWorkload_AndRedactsPrivacyBeforeCallingProvider()
    {
        await using var db = TestDbContextFactory.CreateContext();
        var (admin, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "admin@example.com", AppRoles.Admin);
        var (requester, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "req@example.com", AppRoles.Requester);
        var (category, subCat) = await TestDbContextFactory.SeedCategoryAsync(db);
        var otherSubCat = new SubCategory
        {
            Id = Guid.NewGuid(),
            CategoryId = category.Id,
            Name = "Other Sub",
            Description = "Other",
            DefaultPriority = TicketPriority.Low,
            IsActive = true,
            CreatedAtUtc = DateTimeOffset.UtcNow
        };
        db.SubCategories.Add(otherSubCat);

        // Eligible & available candidates
        var (eligibleA, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "a@example.com", AppRoles.Assignee);
        var (eligibleB, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "b@example.com", AppRoles.Assignee);

        // Excluded candidates: inactive, non-assignee, unmapped, unavailable
        var (inactiveUser, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "inactive@example.com", AppRoles.Assignee, isActive: false);
        var (nonAssignee, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "nonassignee@example.com", AppRoles.Requester);
        var (unmappedUser, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "unmapped@example.com", AppRoles.Assignee);
        var (unavailableUser, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "unavail@example.com", AppRoles.Assignee);

        db.AssigneeCategoryMappings.AddRange(
            new AssigneeCategoryMapping { Id = Guid.NewGuid(), AssigneeId = eligibleA.Id, SubCategoryId = subCat.Id, CreatedAtUtc = DateTimeOffset.UtcNow },
            new AssigneeCategoryMapping { Id = Guid.NewGuid(), AssigneeId = eligibleB.Id, SubCategoryId = subCat.Id, CreatedAtUtc = DateTimeOffset.UtcNow },
            new AssigneeCategoryMapping { Id = Guid.NewGuid(), AssigneeId = inactiveUser.Id, SubCategoryId = subCat.Id, CreatedAtUtc = DateTimeOffset.UtcNow },
            new AssigneeCategoryMapping { Id = Guid.NewGuid(), AssigneeId = nonAssignee.Id, SubCategoryId = subCat.Id, CreatedAtUtc = DateTimeOffset.UtcNow },
            new AssigneeCategoryMapping { Id = Guid.NewGuid(), AssigneeId = unmappedUser.Id, SubCategoryId = otherSubCat.Id, CreatedAtUtc = DateTimeOffset.UtcNow },
            new AssigneeCategoryMapping { Id = Guid.NewGuid(), AssigneeId = unavailableUser.Id, SubCategoryId = subCat.Id, CreatedAtUtc = DateTimeOffset.UtcNow }
        );

        db.AssigneeAvailabilities.AddRange(
            new AssigneeAvailability { Id = Guid.NewGuid(), AssigneeId = eligibleA.Id, IsAvailable = true, UpdatedAtUtc = DateTimeOffset.UtcNow },
            new AssigneeAvailability { Id = Guid.NewGuid(), AssigneeId = eligibleB.Id, IsAvailable = true, UpdatedAtUtc = DateTimeOffset.UtcNow },
            new AssigneeAvailability { Id = Guid.NewGuid(), AssigneeId = inactiveUser.Id, IsAvailable = true, UpdatedAtUtc = DateTimeOffset.UtcNow },
            new AssigneeAvailability { Id = Guid.NewGuid(), AssigneeId = nonAssignee.Id, IsAvailable = true, UpdatedAtUtc = DateTimeOffset.UtcNow },
            new AssigneeAvailability { Id = Guid.NewGuid(), AssigneeId = unmappedUser.Id, IsAvailable = true, UpdatedAtUtc = DateTimeOffset.UtcNow },
            new AssigneeAvailability { Id = Guid.NewGuid(), AssigneeId = unavailableUser.Id, IsAvailable = false, UpdatedAtUtc = DateTimeOffset.UtcNow }
        );

        var targetTicket = await TestDbContextFactory.SeedTicketAsync(
            db,
            requester.Id,
            subCat.Id,
            status: TicketStatus.New,
            assignedToId: eligibleA.Id);
        targetTicket.Title = "Salary issue for alice@company.com";
        targetTicket.Description = "PAN ABCDE1234F INR 85000 delay";

        // Workload tickets: eligibleA has 2 open + 1 resolved; eligibleB has 0 open
        await TestDbContextFactory.SeedTicketAsync(db, requester.Id, subCat.Id, status: TicketStatus.InProgress, assignedToId: eligibleA.Id);
        await TestDbContextFactory.SeedTicketAsync(db, requester.Id, subCat.Id, status: TicketStatus.Blocked, assignedToId: eligibleA.Id);
        await TestDbContextFactory.SeedTicketAsync(db, requester.Id, subCat.Id, status: TicketStatus.Resolved, assignedToId: eligibleA.Id);
        await db.SaveChangesAsync();

        AiAssignmentRecommendationInput? capturedInput = null;
        var providerMock = new Mock<IAiProvider>();
        providerMock
            .Setup(p => p.RecommendAssigneesAsync(It.IsAny<AiAssignmentRecommendationInput>(), It.IsAny<CancellationToken>()))
            .Callback<AiAssignmentRecommendationInput, CancellationToken>((inp, _) => capturedInput = inp)
            .ReturnsAsync(new AiAssignmentRecommendationOutput(
                [
                    new AiAssignmentRankedCandidateOutput("Candidate A", 1, "Lowest open workload (0)."),
                    new AiAssignmentRankedCandidateOutput("Candidate B", 2, "Has 2 open tickets.")
                ],
                "gemini-test"));

        var service = new AssignmentRecommendationService(
            db,
            providerMock.Object,
            EnabledAiOptions,
            NullLogger<AssignmentRecommendationService>.Instance);

        var result = await service.RecommendAsync(targetTicket.Id, admin.Id);

        Assert.True(result.Succeeded);
        Assert.Equal(AssignmentRecommendationStatuses.Success, result.Data!.Status);
        Assert.Equal(2, result.Data.Recommendations.Count);

        Assert.Equal(eligibleB.Id, result.Data.Recommendations[0].AssigneeId);
        Assert.Equal(0, result.Data.Recommendations[0].OpenWorkloadCount);
        Assert.Equal(1, result.Data.Recommendations[0].Rank);

        Assert.Equal(eligibleA.Id, result.Data.Recommendations[1].AssigneeId);
        Assert.Equal(2, result.Data.Recommendations[1].OpenWorkloadCount);
        Assert.Equal(2, result.Data.Recommendations[1].Rank);

        Assert.NotNull(capturedInput);
        Assert.Equal(2, capturedInput!.Candidates.Count);
        Assert.Equal("Candidate A", capturedInput.Candidates[0].CandidateKey);
        Assert.Equal("Candidate B", capturedInput.Candidates[1].CandidateKey);
        Assert.DoesNotContain("alice@company.com", capturedInput.RedactedTitle);
        Assert.DoesNotContain("ABCDE1234F", capturedInput.RedactedDescription);
        Assert.DoesNotContain("85000", capturedInput.RedactedDescription);

        var persistedTicket = await db.Tickets.AsNoTracking().FirstAsync(t => t.Id == targetTicket.Id);
        Assert.Equal(eligibleA.Id, persistedTicket.AssignedToId);
    }

    [Fact]
    public async Task RecommendAsync_AllowsValidSubsetOfCandidates()
    {
        await using var db = TestDbContextFactory.CreateContext();
        var (admin, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "admin@example.com", AppRoles.Admin);
        var (requester, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "req@example.com", AppRoles.Requester);
        var (a1, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "a1@example.com", AppRoles.Assignee);
        var (a2, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "a2@example.com", AppRoles.Assignee);
        var (_, subCat) = await TestDbContextFactory.SeedCategoryAsync(db);
        db.AssigneeCategoryMappings.AddRange(
            new AssigneeCategoryMapping { Id = Guid.NewGuid(), AssigneeId = a1.Id, SubCategoryId = subCat.Id, CreatedAtUtc = DateTimeOffset.UtcNow },
            new AssigneeCategoryMapping { Id = Guid.NewGuid(), AssigneeId = a2.Id, SubCategoryId = subCat.Id, CreatedAtUtc = DateTimeOffset.UtcNow });
        db.AssigneeAvailabilities.AddRange(
            new AssigneeAvailability { Id = Guid.NewGuid(), AssigneeId = a1.Id, IsAvailable = true, UpdatedAtUtc = DateTimeOffset.UtcNow },
            new AssigneeAvailability { Id = Guid.NewGuid(), AssigneeId = a2.Id, IsAvailable = true, UpdatedAtUtc = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();

        var ticket = await TestDbContextFactory.SeedTicketAsync(db, requester.Id, subCat.Id);

        var providerMock = new Mock<IAiProvider>();
        providerMock
            .Setup(p => p.RecommendAssigneesAsync(It.IsAny<AiAssignmentRecommendationInput>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AiAssignmentRecommendationOutput(
                [new AiAssignmentRankedCandidateOutput("Candidate A", 1, "Top candidate based on workload.")],
                "gemini-test"));

        var service = new AssignmentRecommendationService(
            db,
            providerMock.Object,
            EnabledAiOptions,
            NullLogger<AssignmentRecommendationService>.Instance);

        var result = await service.RecommendAsync(ticket.Id, admin.Id);
        Assert.Equal(AssignmentRecommendationStatuses.Success, result.Data!.Status);
        Assert.Single(result.Data.Recommendations);
    }

    [Theory]
    [InlineData("Candidate A", 1, "Candidate B", 1)] // Duplicate rank
    [InlineData("Candidate A", 0, "Candidate B", 2)] // Non-positive rank
    [InlineData("Candidate A", 1, "Candidate B", 3)] // Rank > supplied candidate count (2)
    [InlineData("Candidate A", 1, "Candidate A", 2)] // Duplicate candidate key
    [InlineData("Candidate A", 1, "Candidate Z", 2)] // Unknown candidate key
    public async Task RecommendAsync_InvalidRankingOrCandidateKeys_ReturnsInvalidAiResponse(
        string key1,
        int rank1,
        string key2,
        int rank2)
    {
        await using var db = TestDbContextFactory.CreateContext();
        var (admin, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "admin@example.com", AppRoles.Admin);
        var (requester, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "req@example.com", AppRoles.Requester);
        var (a1, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "a1@example.com", AppRoles.Assignee);
        var (a2, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "a2@example.com", AppRoles.Assignee);
        var (_, subCat) = await TestDbContextFactory.SeedCategoryAsync(db);
        db.AssigneeCategoryMappings.AddRange(
            new AssigneeCategoryMapping { Id = Guid.NewGuid(), AssigneeId = a1.Id, SubCategoryId = subCat.Id, CreatedAtUtc = DateTimeOffset.UtcNow },
            new AssigneeCategoryMapping { Id = Guid.NewGuid(), AssigneeId = a2.Id, SubCategoryId = subCat.Id, CreatedAtUtc = DateTimeOffset.UtcNow });
        db.AssigneeAvailabilities.AddRange(
            new AssigneeAvailability { Id = Guid.NewGuid(), AssigneeId = a1.Id, IsAvailable = true, UpdatedAtUtc = DateTimeOffset.UtcNow },
            new AssigneeAvailability { Id = Guid.NewGuid(), AssigneeId = a2.Id, IsAvailable = true, UpdatedAtUtc = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();

        var ticket = await TestDbContextFactory.SeedTicketAsync(db, requester.Id, subCat.Id);

        var providerMock = new Mock<IAiProvider>();
        providerMock
            .Setup(p => p.RecommendAssigneesAsync(It.IsAny<AiAssignmentRecommendationInput>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AiAssignmentRecommendationOutput(
                [
                    new AiAssignmentRankedCandidateOutput(key1, rank1, "Reason 1"),
                    new AiAssignmentRankedCandidateOutput(key2, rank2, "Reason 2")
                ],
                "gemini-test"));

        var service = new AssignmentRecommendationService(
            db,
            providerMock.Object,
            EnabledAiOptions,
            NullLogger<AssignmentRecommendationService>.Instance);

        var result = await service.RecommendAsync(ticket.Id, admin.Id);
        Assert.True(result.Succeeded);
        Assert.Equal(AssignmentRecommendationStatuses.InvalidAiResponse, result.Data!.Status);
        Assert.Empty(result.Data.Recommendations);
    }

    [Fact]
    public async Task RecommendAsync_NoEligibleCandidates_ReturnsNoEligibleCandidatesWithoutCallingProvider()
    {
        await using var db = TestDbContextFactory.CreateContext();
        var (admin, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "admin@example.com", AppRoles.Admin);
        var (requester, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "req@example.com", AppRoles.Requester);
        var (_, subCat) = await TestDbContextFactory.SeedCategoryAsync(db);
        var ticket = await TestDbContextFactory.SeedTicketAsync(db, requester.Id, subCat.Id);

        var providerMock = new Mock<IAiProvider>(MockBehavior.Strict);
        var service = new AssignmentRecommendationService(
            db,
            providerMock.Object,
            EnabledAiOptions,
            NullLogger<AssignmentRecommendationService>.Instance);

        var result = await service.RecommendAsync(ticket.Id, admin.Id);

        Assert.True(result.Succeeded);
        Assert.Equal(AssignmentRecommendationStatuses.NoEligibleCandidates, result.Data!.Status);
        Assert.Empty(result.Data.Recommendations);
        providerMock.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(typeof(JsonException), AssignmentRecommendationStatuses.InvalidAiResponse)]
    [InlineData(typeof(InvalidOperationException), AssignmentRecommendationStatuses.InvalidAiResponse)]
    [InlineData(typeof(TaskCanceledException), AssignmentRecommendationStatuses.AiUnavailable)]
    [InlineData(typeof(HttpRequestException), AssignmentRecommendationStatuses.AiUnavailable)]
    public async Task RecommendAsync_ProviderErrors_ReturnSafeStatusWithoutThrowing(
        Type exceptionType,
        string expectedStatus)
    {
        await using var db = TestDbContextFactory.CreateContext();
        var (admin, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "admin@example.com", AppRoles.Admin);
        var (requester, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "req@example.com", AppRoles.Requester);
        var (assignee, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "asg@example.com", AppRoles.Assignee);
        var (_, subCat) = await TestDbContextFactory.SeedCategoryAsync(db);
        db.AssigneeCategoryMappings.Add(new AssigneeCategoryMapping { Id = Guid.NewGuid(), AssigneeId = assignee.Id, SubCategoryId = subCat.Id, CreatedAtUtc = DateTimeOffset.UtcNow });
        db.AssigneeAvailabilities.Add(new AssigneeAvailability { Id = Guid.NewGuid(), AssigneeId = assignee.Id, IsAvailable = true, UpdatedAtUtc = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();

        var ticket = await TestDbContextFactory.SeedTicketAsync(db, requester.Id, subCat.Id);

        var providerMock = new Mock<IAiProvider>();
        var ex = (Exception)Activator.CreateInstance(exceptionType, "Simulated failure")!;
        providerMock
            .Setup(p => p.RecommendAssigneesAsync(It.IsAny<AiAssignmentRecommendationInput>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(ex);

        var service = new AssignmentRecommendationService(
            db,
            providerMock.Object,
            EnabledAiOptions,
            NullLogger<AssignmentRecommendationService>.Instance);

        var result = await service.RecommendAsync(ticket.Id, admin.Id);

        Assert.True(result.Succeeded);
        Assert.Equal(expectedStatus, result.Data!.Status);
        Assert.Empty(result.Data.Recommendations);
    }

    [Fact]
    public async Task RecommendAsync_EnforcesAdminOnlyAuthorization()
    {
        var authorizeAttr = typeof(AssignmentRecommendationsController)
            .GetCustomAttributes(typeof(AuthorizeAttribute), inherit: true)
            .Cast<AuthorizeAttribute>()
            .Single();
        Assert.Equal(AuthorizationPolicies.AdminOnly, authorizeAttr.Policy);

        await using var db = TestDbContextFactory.CreateContext();
        var (requester, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "req@example.com", AppRoles.Requester);
        var (assignee, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "asg@example.com", AppRoles.Assignee);
        var (_, subCat) = await TestDbContextFactory.SeedCategoryAsync(db);
        var ticket = await TestDbContextFactory.SeedTicketAsync(db, requester.Id, subCat.Id);

        var service = new AssignmentRecommendationService(
            db,
            new Mock<IAiProvider>(MockBehavior.Strict).Object,
            EnabledAiOptions,
            NullLogger<AssignmentRecommendationService>.Instance);

        var reqResult = await service.RecommendAsync(ticket.Id, requester.Id);
        Assert.False(reqResult.Succeeded);
        Assert.Equal(TicketOperationErrorKind.Forbidden, reqResult.ErrorKind);

        var asgResult = await service.RecommendAsync(ticket.Id, assignee.Id);
        Assert.False(asgResult.Succeeded);
        Assert.Equal(TicketOperationErrorKind.Forbidden, asgResult.ErrorKind);
    }

    [Fact]
    public async Task StaleRecommendation_WhenAssigneeBecomesUnavailable_IsRejectedByManualAssignment()
    {
        await using var db = TestDbContextFactory.CreateContext();
        var (admin, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "admin@example.com", AppRoles.Admin);
        var (requester, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "req@example.com", AppRoles.Requester);
        var (assignee, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "asg@example.com", AppRoles.Assignee);
        var (_, subCat) = await TestDbContextFactory.SeedCategoryAsync(db);
        db.AssigneeCategoryMappings.Add(new AssigneeCategoryMapping { Id = Guid.NewGuid(), AssigneeId = assignee.Id, SubCategoryId = subCat.Id, CreatedAtUtc = DateTimeOffset.UtcNow });
        db.AssigneeAvailabilities.Add(new AssigneeAvailability { Id = Guid.NewGuid(), AssigneeId = assignee.Id, IsAvailable = true, UpdatedAtUtc = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();

        var ticket = await TestDbContextFactory.SeedTicketAsync(db, requester.Id, subCat.Id);

        // 1. Generate valid recommendation while assignee is available
        var providerMock = new Mock<IAiProvider>();
        providerMock
            .Setup(p => p.RecommendAssigneesAsync(It.IsAny<AiAssignmentRecommendationInput>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AiAssignmentRecommendationOutput(
                [new AiAssignmentRankedCandidateOutput("Candidate A", 1, "Available with 0 open tickets.")],
                "gemini-test"));

        var recService = new AssignmentRecommendationService(
            db,
            providerMock.Object,
            EnabledAiOptions,
            NullLogger<AssignmentRecommendationService>.Instance);

        var recResult = await recService.RecommendAsync(ticket.Id, admin.Id);
        Assert.Equal(AssignmentRecommendationStatuses.Success, recResult.Data!.Status);
        var recommendedAssigneeId = recResult.Data.Recommendations[0].AssigneeId;
        Assert.Equal(assignee.Id, recommendedAssigneeId);

        // 2. Assignee becomes unavailable before Admin confirms assignment
        var availabilityService = new AssigneeAvailabilityService(db, NullLogger<AssigneeAvailabilityService>.Instance);
        var availUpdate = await availabilityService.UpdateAvailabilityAsync(assignee.Id, false);
        Assert.True(availUpdate.Succeeded);

        // 3. Attempt manual assignment using the stale recommendation
        var notificationMock = new Mock<INotificationService>(MockBehavior.Strict);
        var emailMock = new Mock<IEmailService>(MockBehavior.Strict);
        var assignmentService = new TicketAssignmentService(
            db,
            notificationMock.Object,
            emailMock.Object,
            NullLogger<TicketAssignmentService>.Instance,
            new HelpDesk.Tests.TestHelpers.NoOpAuditService());

        var assignResult = await assignmentService.AssignTicketManuallyAsync(
            ticket.Id,
            recommendedAssigneeId,
            admin.Id,
            "Confirming AI recommendation");

        // 4. Rejected safely with no side effects
        Assert.False(assignResult.Succeeded);
        Assert.Equal(TicketOperationErrorKind.ValidationOrBusinessRule, assignResult.ErrorKind);

        var persistedTicket = await db.Tickets.AsNoTracking().FirstAsync(t => t.Id == ticket.Id);
        Assert.Null(persistedTicket.AssignedToId);
        Assert.Empty(await db.TicketAssignmentHistories.AsNoTracking().ToListAsync());
        notificationMock.VerifyNoOtherCalls();
        emailMock.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task ExistingManualAndAutomaticAssignment_RemainFunctional()
    {
        await using var db = TestDbContextFactory.CreateContext();
        var (admin, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "admin@example.com", AppRoles.Admin);
        var (requester, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "req@example.com", AppRoles.Requester);
        var (a1, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "a1@example.com", AppRoles.Assignee);
        var (a2, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "a2@example.com", AppRoles.Assignee);
        var (_, subCat) = await TestDbContextFactory.SeedCategoryAsync(db);
        db.AssigneeCategoryMappings.AddRange(
            new AssigneeCategoryMapping { Id = Guid.NewGuid(), AssigneeId = a1.Id, SubCategoryId = subCat.Id, CreatedAtUtc = DateTimeOffset.UtcNow },
            new AssigneeCategoryMapping { Id = Guid.NewGuid(), AssigneeId = a2.Id, SubCategoryId = subCat.Id, CreatedAtUtc = DateTimeOffset.UtcNow });
        db.AssigneeAvailabilities.AddRange(
            new AssigneeAvailability { Id = Guid.NewGuid(), AssigneeId = a1.Id, IsAvailable = true, UpdatedAtUtc = DateTimeOffset.UtcNow },
            new AssigneeAvailability { Id = Guid.NewGuid(), AssigneeId = a2.Id, IsAvailable = true, UpdatedAtUtc = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();

        await TestDbContextFactory.SeedTicketAsync(db, requester.Id, subCat.Id, status: TicketStatus.InProgress, assignedToId: a1.Id);
        var ticketForAuto = await TestDbContextFactory.SeedTicketAsync(db, requester.Id, subCat.Id);
        var ticketForManual = await TestDbContextFactory.SeedTicketAsync(db, requester.Id, subCat.Id);

        var notificationMock = new Mock<INotificationService>();
        notificationMock
            .Setup(n => n.StageTicketNotificationsAsync(
                It.IsAny<Guid>(),
                It.IsAny<IReadOnlyCollection<Guid>>(),
                It.IsAny<bool>(),
                It.IsAny<Guid>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<DateTimeOffset>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);

        var emailMock = new Mock<IEmailService>();
        var assignmentService = new TicketAssignmentService(
            db,
            notificationMock.Object,
            emailMock.Object,
            NullLogger<TicketAssignmentService>.Instance,
            new HelpDesk.Tests.TestHelpers.NoOpAuditService());

        var autoRes = await assignmentService.AssignTicketAutomaticallyAsync(ticketForAuto.Id, admin.Id);
        Assert.True(autoRes.Succeeded);
        Assert.Equal(a2.Id, autoRes.Data!.AssignedToId); // Lowest workload (0 vs 1)

        var manualRes = await assignmentService.AssignTicketManuallyAsync(ticketForManual.Id, a1.Id, admin.Id, "Manual assign");
        Assert.True(manualRes.Succeeded);
        Assert.Equal(a1.Id, manualRes.Data!.AssignedToId);
    }

    // -------------------------------------------------------------------------
    // Direct OpenAiCompatibleAiProvider.RecommendAssigneesAsync Parsing Tests
    // -------------------------------------------------------------------------

    [Fact]
    public async Task OpenAiProvider_RecommendAssigneesAsync_ParsesValidJson_AndTruncatesLongExplanation()
    {
        var longExp = new string('x', 2500);
        var contentJson = JsonSerializer.Serialize(new
        {
            recommendations = new[]
            {
                new { candidateKey = "Candidate A", rank = 1, explanation = longExp }
            }
        });

        var provider = CreateProviderWithChatContent(contentJson);
        var output = await provider.RecommendAssigneesAsync(SampleProviderInput());

        Assert.Single(output.Recommendations);
        Assert.Equal("Candidate A", output.Recommendations[0].CandidateKey);
        Assert.Equal(1, output.Recommendations[0].Rank);
        Assert.Equal(2000, output.Recommendations[0].Explanation.Length);
    }

    [Theory]
    [InlineData("not-json")]
    [InlineData("{}")]
    [InlineData("{\"recommendations\":\"not-an-array\"}")]
    [InlineData("{\"recommendations\":[]}")]
    [InlineData("{\"recommendations\":[{\"rank\":1,\"explanation\":\"missing key\"}]}")]
    [InlineData("{\"recommendations\":[{\"candidateKey\":\"Candidate A\",\"rank\":1}]}")]
    [InlineData("{\"recommendations\":[{\"candidateKey\":\"Candidate A\",\"rank\":1,\"explanation\":\"   \"}]}")]
    [InlineData("{\"recommendations\":[{\"candidateKey\":\"Candidate A\",\"rank\":0,\"explanation\":\"zero rank\"}]}")]
    [InlineData("{\"recommendations\":[{\"candidateKey\":\"Candidate A\",\"rank\":-1,\"explanation\":\"neg rank\"}]}")]
    [InlineData("{\"recommendations\":[{\"candidateKey\":\"Candidate A\",\"rank\":1,\"explanation\":\"r1\"},{\"candidateKey\":\"Candidate B\",\"rank\":1,\"explanation\":\"dup rank\"}]}")]
    public async Task OpenAiProvider_RecommendAssigneesAsync_RejectsInvalidResponses(string contentJson)
    {
        var provider = CreateProviderWithChatContent(contentJson);

        await Assert.ThrowsAnyAsync<Exception>(() => provider.RecommendAssigneesAsync(SampleProviderInput()));
    }

    [Fact]
    public async Task OpenAiProvider_RecommendAssigneesAsync_HandlesHttpFailureTimeoutAndDisabledConfig()
    {
        var httpFailureProvider = CreateProviderWithHandler(new FakeHttpMessageHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.InternalServerError) { Content = new StringContent("error") }));
        await Assert.ThrowsAsync<HttpRequestException>(() =>
            httpFailureProvider.RecommendAssigneesAsync(SampleProviderInput()));

        var timeoutProvider = CreateProviderWithHandler(new FakeHttpMessageHandler(_ =>
            throw new TaskCanceledException("Simulated timeout")));
        await Assert.ThrowsAsync<TimeoutException>(() =>
            timeoutProvider.RecommendAssigneesAsync(SampleProviderInput()));

        var disabledProvider = new OpenAiCompatibleAiProvider(
            new HttpClient(new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK))),
            Options.Create(new AiOptions { Enabled = false }),
            NullLogger<OpenAiCompatibleAiProvider>.Instance);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            disabledProvider.RecommendAssigneesAsync(SampleProviderInput()));
    }

    private static AiAssignmentRecommendationInput SampleProviderInput() =>
        new(
            "Finance & Payroll",
            "Salary Payment Delay",
            TicketPriority.High,
            "Redacted title",
            "Redacted description",
            [
                new AiAssignmentCandidateInput("Candidate A", 0),
                new AiAssignmentCandidateInput("Candidate B", 2)
            ]);

    private static OpenAiCompatibleAiProvider CreateProviderWithChatContent(string contentJson)
    {
        var envelope = JsonSerializer.Serialize(new
        {
            model = "gemini-test",
            choices = new[]
            {
                new
                {
                    message = new
                    {
                        content = contentJson
                    }
                }
            }
        });

        return CreateProviderWithHandler(new FakeHttpMessageHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(envelope, Encoding.UTF8, "application/json")
            }));
    }

    private static OpenAiCompatibleAiProvider CreateProviderWithHandler(HttpMessageHandler handler) =>
        new(
            new HttpClient(handler),
            EnabledAiOptions,
            NullLogger<OpenAiCompatibleAiProvider>.Instance);

    private sealed class FakeHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }
}
