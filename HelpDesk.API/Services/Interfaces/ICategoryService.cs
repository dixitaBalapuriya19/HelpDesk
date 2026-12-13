using HelpDesk.API.DTOs.Categories;

namespace HelpDesk.API.Services.Interfaces;

/// <summary>
/// Defines category and subcategory management and visibility-scoped retrieval operations.
/// </summary>
public interface ICategoryService
{
    Task<TicketOperationResult<IReadOnlyList<CategoryResponseDto>>> GetCategoriesAsync(
        Guid currentUserId,
        bool includeInactive = false,
        CancellationToken cancellationToken = default);

    Task<TicketOperationResult<CategoryResponseDto>> GetCategoryByIdAsync(
        Guid categoryId,
        Guid currentUserId,
        bool includeInactive = false,
        CancellationToken cancellationToken = default);

    Task<TicketOperationResult<CategoryResponseDto>> CreateCategoryAsync(
        CreateCategoryRequestDto request,
        Guid currentUserId,
        CancellationToken cancellationToken = default);

    Task<TicketOperationResult<CategoryResponseDto>> UpdateCategoryAsync(
        Guid categoryId,
        UpdateCategoryRequestDto request,
        Guid currentUserId,
        CancellationToken cancellationToken = default);

    Task<TicketOperationResult<CategoryResponseDto>> UpdateCategoryStatusAsync(
        Guid categoryId,
        bool isActive,
        Guid currentUserId,
        CancellationToken cancellationToken = default);

    Task<TicketOperationResult<IReadOnlyList<SubCategoryResponseDto>>> GetSubCategoriesAsync(
        Guid currentUserId,
        Guid? categoryId = null,
        bool includeInactive = false,
        CancellationToken cancellationToken = default);

    Task<TicketOperationResult<SubCategoryResponseDto>> GetSubCategoryByIdAsync(
        Guid subCategoryId,
        Guid currentUserId,
        bool includeInactive = false,
        CancellationToken cancellationToken = default);

    Task<TicketOperationResult<SubCategoryResponseDto>> CreateSubCategoryAsync(
        CreateSubCategoryRequestDto request,
        Guid currentUserId,
        CancellationToken cancellationToken = default);

    Task<TicketOperationResult<SubCategoryResponseDto>> UpdateSubCategoryAsync(
        Guid subCategoryId,
        UpdateSubCategoryRequestDto request,
        Guid currentUserId,
        CancellationToken cancellationToken = default);

    Task<TicketOperationResult<SubCategoryResponseDto>> UpdateSubCategoryStatusAsync(
        Guid subCategoryId,
        bool isActive,
        Guid currentUserId,
        CancellationToken cancellationToken = default);
}
