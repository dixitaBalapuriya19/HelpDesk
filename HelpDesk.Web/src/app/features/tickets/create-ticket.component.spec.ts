import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Router, provideRouter } from '@angular/router';
import { CreateTicketComponent } from './create-ticket.component';
import { ATTACHMENT_MAX_FILE_SIZE_BYTES, TicketPriority, TicketStatus } from '../../core/models/helpdesk.models';

@Component({ standalone: true, template: '<div>Ticket Detail</div>' })
class StubDetailComponent {}

describe('CreateTicketComponent (Attachments during Ticket Creation)', () => {
  let httpMock: HttpTestingController;
  let router: Router;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [CreateTicketComponent],
      providers: [
        provideRouter([
          { path: 'tickets', component: StubDetailComponent },
          { path: 'tickets/:id', component: StubDetailComponent }
        ]),
        provideHttpClient(),
        provideHttpClientTesting()
      ]
    }).compileComponents();

    httpMock = TestBed.inject(HttpTestingController);
    router = TestBed.inject(Router);
  });

  afterEach(() => {
    httpMock.verify();
  });

  function setupComponent() {
    const fixture = TestBed.createComponent(CreateTicketComponent);
    const comp = fixture.componentInstance;
    fixture.detectChanges();

    httpMock.expectOne('/api/categories').flush([
      {
        id: 'cat-1',
        name: 'Finance & Payroll',
        description: 'Finance',
        isActive: true,
        subCategories: []
      }
    ]);

    httpMock.expectOne('/api/categories/cat-1/subcategories').flush([
      {
        id: 'sub-1',
        categoryId: 'cat-1',
        categoryName: 'Finance & Payroll',
        name: 'Salary Payment Delay',
        description: 'Delay',
        defaultPriority: TicketPriority.High,
        isActive: true
      }
    ]);

    comp.form.setValue({
      categoryId: 'cat-1',
      subCategoryId: 'sub-1',
      title: 'Missing reimbursement receipt',
      description: 'Attached supporting PDF and PNG files.'
    });
    fixture.detectChanges();
    return { fixture, comp };
  }

  function makeFile(name: string, sizeBytes: number, type: string): File {
    const content = new Uint8Array(Math.min(sizeBytes, 16));
    const file = new File([content], name, { type });
    if (sizeBytes !== content.length) {
      Object.defineProperty(file, 'size', { value: sizeBytes });
    }
    return file;
  }

  it('selects multiple valid files and allows removing individual files', () => {
    const { fixture, comp } = setupComponent();
    const pdf = makeFile('invoice.pdf', 2048, 'application/pdf');
    const png = makeFile('receipt.png', 1024, 'image/png');

    comp.addFiles([pdf, png]);
    fixture.detectChanges();

    expect(comp.selectedFiles().length).toBe(2);
    expect(fixture.nativeElement.textContent).toContain('invoice.pdf');
    expect(fixture.nativeElement.textContent).toContain('receipt.png');

    const firstId = comp.selectedFiles()[0].id;
    comp.removeFile(firstId);
    fixture.detectChanges();

    expect(comp.selectedFiles().length).toBe(1);
    expect(comp.selectedFiles()[0].name).toBe('receipt.png');
  });

  it('rejects unsupported file types and oversized files with clear validation messages', () => {
    const { comp } = setupComponent();
    const badExe = makeFile('script.exe', 512, 'application/octet-stream');
    const legacyDoc = makeFile('legacy.doc', 512, 'application/msword');
    const legacyXls = makeFile('legacy.xls', 512, 'application/vnd.ms-excel');
    const hugePdf = makeFile('huge.pdf', ATTACHMENT_MAX_FILE_SIZE_BYTES + 1, 'application/pdf');
    const validDocx = makeFile('claim.docx', 4096, 'application/vnd.openxmlformats-officedocument.wordprocessingml.document');

    comp.addFiles([badExe, legacyDoc, legacyXls, hugePdf, validDocx]);

    expect(comp.selectedFiles().length).toBe(1);
    expect(comp.selectedFiles()[0].name).toBe('claim.docx');
    expect(comp.attachmentError()).toContain('unsupported file type');
    expect(comp.attachmentError()).toContain('legacy.doc');
    expect(comp.attachmentError()).toContain('legacy.xls');
    expect(comp.attachmentError()).toContain('exceeds the');
  });

  it('creates ticket then uploads attachments sequentially and navigates to Ticket Details', async () => {
    const { comp } = setupComponent();
    const navSpy = vi.spyOn(router, 'navigate');
    const pdf = makeFile('invoice.pdf', 1024, 'application/pdf');
    const jpg = makeFile('bill.jpg', 2048, 'image/jpeg');
    comp.addFiles([pdf, jpg]);

    comp.submit();

    const createReq = httpMock.expectOne('/api/tickets');
    expect(createReq.request.method).toBe('POST');
    createReq.flush({
      id: 't-100',
      ticketNumber: 'HD-100',
      title: 'Missing reimbursement receipt',
      description: 'Desc',
      requesterId: 'u-1',
      requesterName: 'Req',
      subCategoryId: 'sub-1',
      subCategoryName: 'Salary Payment Delay',
      categoryName: 'Finance & Payroll',
      priority: TicketPriority.High,
      status: TicketStatus.New,
      createdAtUtc: '2026-12-12T00:00:00Z'
    });

    await Promise.resolve();
    const upload1 = httpMock.expectOne('/api/tickets/t-100/attachments');
    expect(upload1.request.method).toBe('POST');
    upload1.flush({
      id: 'att-1',
      ticketId: 't-100',
      uploadedByUserId: 'u-1',
      uploadedByName: 'Req',
      originalFileName: 'invoice.pdf',
      contentType: 'application/pdf',
      fileSizeBytes: 1024,
      createdAtUtc: '2026-12-12T00:00:01Z'
    });

    await Promise.resolve();
    const upload2 = httpMock.expectOne('/api/tickets/t-100/attachments');
    expect(upload2.request.method).toBe('POST');
    upload2.flush({
      id: 'att-2',
      ticketId: 't-100',
      uploadedByUserId: 'u-1',
      uploadedByName: 'Req',
      originalFileName: 'bill.jpg',
      contentType: 'image/jpeg',
      fileSizeBytes: 2048,
      createdAtUtc: '2026-12-12T00:00:02Z'
    });

    await new Promise((r) => setTimeout(r, 0));
    expect(navSpy).toHaveBeenCalledWith(['/tickets', 't-100']);
  });

  it('handles ticket creation failure without attempting attachment uploads', () => {
    const { comp } = setupComponent();
    comp.addFiles([makeFile('invoice.pdf', 1024, 'application/pdf')]);

    comp.submit();

    const createReq = httpMock.expectOne('/api/tickets');
    createReq.flush({ message: 'Ticket creation failed' }, { status: 400, statusText: 'Bad Request' });

    httpMock.expectNone('/api/tickets/undefined/attachments');
    expect(comp.submitting()).toBe(false);
    expect(comp.error()).toBe('Ticket creation failed');
    expect(comp.createdTicketId()).toBeNull();
  });

  it('handles partial attachment failure without recreating ticket and supports retry', async () => {
    const { comp } = setupComponent();
    const navSpy = vi.spyOn(router, 'navigate');
    comp.addFiles([
      makeFile('invoice.pdf', 1024, 'application/pdf'),
      makeFile('receipt.png', 2048, 'image/png')
    ]);

    comp.submit();

    httpMock.expectOne('/api/tickets').flush({
      id: 't-200',
      ticketNumber: 'HD-200',
      title: 'Missing reimbursement receipt',
      description: 'Desc',
      requesterId: 'u-1',
      requesterName: 'Req',
      subCategoryId: 'sub-1',
      subCategoryName: 'Salary Payment Delay',
      categoryName: 'Finance & Payroll',
      priority: TicketPriority.High,
      status: TicketStatus.New,
      createdAtUtc: '2026-12-12T00:00:00Z'
    });

    await Promise.resolve();
    httpMock.expectOne('/api/tickets/t-200/attachments').flush({
      id: 'att-1',
      ticketId: 't-200',
      uploadedByUserId: 'u-1',
      uploadedByName: 'Req',
      originalFileName: 'invoice.pdf',
      contentType: 'application/pdf',
      fileSizeBytes: 1024,
      createdAtUtc: '2026-12-12T00:00:01Z'
    });

    await Promise.resolve();
    httpMock
      .expectOne('/api/tickets/t-200/attachments')
      .flush({ message: 'Signature mismatch' }, { status: 400, statusText: 'Bad Request' });

    await new Promise((r) => setTimeout(r, 0));
    expect(comp.createdTicketId()).toBe('t-200');
    expect(comp.partialUploadWarning()).toContain('HD-200');
    expect(comp.hasFailedFiles()).toBe(true);
    expect(navSpy).not.toHaveBeenCalled();

    // Retry failed uploads — must NOT call POST /api/tickets again
    const retryPromise = comp.retryFailedUploads();
    await Promise.resolve();
    httpMock.expectNone('/api/tickets');

    const retryUpload = httpMock.expectOne('/api/tickets/t-200/attachments');
    retryUpload.flush({
      id: 'att-2',
      ticketId: 't-200',
      uploadedByUserId: 'u-1',
      uploadedByName: 'Req',
      originalFileName: 'receipt.png',
      contentType: 'image/png',
      fileSizeBytes: 2048,
      createdAtUtc: '2026-12-12T00:00:03Z'
    });

    await retryPromise;
    expect(navSpy).toHaveBeenCalledWith(['/tickets', 't-200']);
  });
});
