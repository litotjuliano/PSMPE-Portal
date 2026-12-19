using Microsoft.Extensions.DependencyInjection;
using PSMPE.Portal.Application.Chapters;
using PSMPE.Portal.Application.Content;
using PSMPE.Portal.Application.Events;
using PSMPE.Portal.Application.Layouts;
using PSMPE.Portal.Application.Locations;
using PSMPE.Portal.Application.Members;
using PSMPE.Portal.Application.Payments;
using PSMPE.Portal.Application.Payments.Export;

namespace PSMPE.Portal.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddScoped<IContentService, ContentService>();
        services.AddScoped<ILayoutService, LayoutService>();
        services.AddScoped<ILocationService, LocationService>();
        services.AddScoped<IChapterService, ChapterService>();
        services.AddScoped<IMemberService, MemberService>();
        services.AddScoped<IMemberUploadService, MemberUploadService>();
        services.AddScoped<IMembershipDocumentService, MembershipDocumentService>();
        services.AddScoped<IMemberCertificateService, MemberCertificateService>();
        services.AddScoped<IPaymentService, PaymentService>();
        services.AddScoped<IPaymentExportService, PaymentExportService>();
        services.AddScoped<IEventService, EventService>();
        services.AddScoped<IEventPosterService, EventPosterService>();
        return services;
    }
}
