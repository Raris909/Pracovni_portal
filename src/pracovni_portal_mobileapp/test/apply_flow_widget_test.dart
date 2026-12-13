import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intl/date_symbol_data_local.dart';
import 'package:pracovni_portal_mobileapp/features/applications/data/application_repository.dart';
import 'package:pracovni_portal_mobileapp/core/network/list_page.dart';
import 'package:pracovni_portal_mobileapp/features/jobs/domain/job_offer_model.dart';
import 'package:pracovni_portal_mobileapp/features/jobs/presentation/job_detail_screen.dart';
import 'package:pracovni_portal_mobileapp/features/jobs/presentation/jobs_feed_controller.dart';
import 'package:pracovni_portal_mobileapp/features/profile/data/profile_repository.dart';
import 'package:pracovni_portal_mobileapp/features/profile/domain/candidate_profile_model.dart';

JobOfferDetail _job() => JobOfferDetail.fromJson({
      'id': 'j1',
      'company': {'id': 'c1', 'name': 'TechNova'},
      'title': 'Flutter vývojář',
      'description': 'Vývoj mobilní aplikace.',
      'requirements': 'Dart',
      'workMode': 'remote',
      'employmentType': 'full_time',
      'location': 'Praha',
    });

Future<void> _openApplySheet(WidgetTester tester, List<CandidateDocument> documents) async {
  await tester.pumpWidget(ProviderScope(
    overrides: [
      jobDetailProvider.overrideWith((ref, id) async => _job()),
      jobApplicationProvider.overrideWith((ref, id) async => null),
      documentsProvider.overrideWith((ref, offset) async => ListPage(documents.skip(offset).toList())),
    ],
    child: const MaterialApp(home: JobDetailScreen(jobId: 'j1')),
  ));
  await tester.pumpAndSettle();
  await tester.tap(find.text('Odpovědět na nabídku'));
  await tester.pumpAndSettle();
}

FilledButton _submitButton(WidgetTester tester) =>
    tester.widget<FilledButton>(find.widgetWithText(FilledButton, 'Odeslat přihlášku'));

void main() {
  setUpAll(() async {
    await initializeDateFormatting('cs');
  });

  testWidgets('the application cannot be submitted without an uploaded CV', (tester) async {
    await _openApplySheet(tester, const []);

    expect(find.text('Nemáte nahraný životopis'), findsOneWidget);
    expect(find.text('Nahrát životopis'), findsOneWidget);
    expect(_submitButton(tester).onPressed, isNull);
  });

  testWidgets('the application can be submitted when the current CV is attached', (tester) async {
    await _openApplySheet(tester, [
      CandidateDocument(
        id: 'd1',
        kind: 'cv',
        originalFilename: 'zivotopis.pdf',
        mimeType: 'application/pdf',
        sizeBytes: 2048,
        isCurrentCv: true,
        createdAt: DateTime(2026, 12, 1),
      ),
    ]);

    expect(find.text('Nemáte nahraný životopis'), findsNothing);
    expect(find.text('zivotopis.pdf'), findsOneWidget);
    expect(_submitButton(tester).onPressed, isNotNull);
  });

  testWidgets('keeps CV selection across document pages', (tester) async {
    await _openApplySheet(tester, List.generate(21, (i) => CandidateDocument(
      id: 'd$i',
      kind: 'cv',
      originalFilename: 'cv$i.pdf',
      mimeType: 'application/pdf',
      sizeBytes: 2048,
      isCurrentCv: i == 0,
      createdAt: DateTime(2026, 12, 1),
    )));
    expect(find.text('cv20.pdf'), findsNothing);
    final next = find.byTooltip('Další stránka');
    await tester.ensureVisible(next);
    await tester.pumpAndSettle();
    await tester.tap(next);
    await tester.pumpAndSettle();
    await tester.ensureVisible(find.text('cv20.pdf'));
    await tester.tap(find.text('cv20.pdf'));
    await tester.pumpAndSettle();
    expect(find.text('Vybrané dokumenty: 2'), findsOneWidget);
    await tester.tap(find.byTooltip('Předchozí stránka'));
    await tester.pumpAndSettle();
    expect(find.text('cv0.pdf'), findsOneWidget);
    expect(find.text('Vybrané dokumenty: 2'), findsOneWidget);
  });
}
