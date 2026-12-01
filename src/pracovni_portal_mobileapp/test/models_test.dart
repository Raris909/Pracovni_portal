import 'package:flutter_test/flutter_test.dart';
import 'package:pracovni_portal_mobileapp/features/applications/domain/application_model.dart';
import 'package:pracovni_portal_mobileapp/features/auth/domain/user_model.dart';
import 'package:pracovni_portal_mobileapp/features/chat/domain/chat_models.dart';
import 'package:pracovni_portal_mobileapp/features/jobs/domain/job_offer_model.dart';
import 'package:pracovni_portal_mobileapp/features/profile/domain/candidate_profile_model.dart';
import 'package:pracovni_portal_mobileapp/features/profile/domain/cv_review_model.dart';

void main() {
  group('Jobs', () {
    test('parses list item', () {
      final job = JobOfferSummary.fromJson({
        'id': 'j1',
        'title': 'Flutter Developer',
        'companyName': 'TechNova',
        'location': null,
        'workMode': 'remote',
      });
      expect(job.workMode, WorkMode.remote);
      expect(job.location, isNull);
    });

    Map<String, dynamic> detailJson({Object? min = 65000, Object? max = 85000}) => {
          'id': 'j1',
          'company': {
            'id': 'c1',
            'name': 'TechNova',
            'countryCode': 'CZ',
            'createdAt': '2026-01-01T00:00:00+00:00',
            'updatedAt': '2026-01-01T00:00:00+00:00',
          },
          'title': 'Flutter Developer',
          'description': 'Popis',
          'requirements': '',
          'workMode': 'hybrid',
          'employmentType': 'full_time',
          'salaryMin': min,
          'salaryMax': max,
          'salaryCurrency': 'CZK',
          'salaryPeriod': 'month',
          'publishedAt': '2026-11-01T10:00:00+00:00',
          'applicationDeadline': null,
        };

    test('formats salary range', () {
      final job = JobOfferDetail.fromJson(detailJson());
      expect(job.formattedSalary, '65\u00A0000 – 85\u00A0000 CZK / měs.');
      expect(job.employmentType, EmploymentType.fullTime);
    });

    test('handles missing salary', () {
      final job = JobOfferDetail.fromJson(detailJson(min: null, max: null));
      expect(job.hasSalary, isFalse);
      expect(job.formattedSalary, 'Mzda neuvedena');
    });
  });

  group('Applications', () {
    test('sorts stages by position and exposes interview rules', () {
      final detail = ApplicationDetail.fromJson({
        'id': 'a1',
        'jobOfferId': 'j1',
        'jobTitle': 'Dev',
        'companyName': 'ACME',
        'status': 'in_progress',
        'attachedDocuments': [],
        'stages': [
          {'stageId': 's2', 'name': 'Pohovor', 'kind': 'interview', 'position': 2, 'status': 'pending'},
          {'stageId': 's1', 'name': 'Screening', 'kind': 'screening', 'position': 1, 'status': 'passed'},
        ],
        'conversationId': 'conv1',
        'submittedAt': '2026-11-01T10:00:00+00:00',
        'updatedAt': '2026-11-02T10:00:00+00:00',
      });
      expect(detail.stages.map((s) => s.stageId), ['s1', 's2']);
      expect(detail.stages.last.isInterview && detail.stages.last.isOpen, isTrue);
      expect(detail.stages.first.isOpen, isFalse);
      expect(detail.status.isClosed, isFalse);
      expect(detail.conversationId, 'conv1');
    });

    test('booking can be cancelled only when confirmed and in the future', () {
      InterviewBooking booking(String status, DateTime start) => InterviewBooking(
            id: 'b',
            slotId: 's',
            status: status,
            startsAt: start,
            endsAt: start.add(const Duration(hours: 1)),
          );
      final future = DateTime.now().add(const Duration(days: 1));
      final past = DateTime.now().subtract(const Duration(days: 1));
      expect(booking('confirmed', future).canCancel, isTrue);
      expect(booking('confirmed', past).canCancel, isFalse);
      expect(booking('cancelled', future).canCancel, isFalse);
    });

    test('overview picks the confirmed booking', () {
      final start = DateTime.now().add(const Duration(days: 2));
      final overview = InterviewOverview(slots: const [], bookings: [
        InterviewBooking(
            id: 'old', slotId: 's1', status: 'cancelled', startsAt: start, endsAt: start),
        InterviewBooking(
            id: 'new', slotId: 's2', status: 'confirmed', startsAt: start, endsAt: start),
      ]);
      expect(overview.activeBooking?.id, 'new');
    });
  });

  group('Profile & CV', () {
    test('parses profile with nested records', () {
      final p = CandidateProfile.fromJson({
        'userId': 'u1',
        'email': 'jan@example.cz',
        'firstName': 'Jan',
        'lastName': 'Novák',
        'city': 'Praha',
        'countryCode': 'CZ',
        'skills': ['Flutter', 'C#'],
        'experiences': [
          {
            'id': 'e1',
            'employer': 'ACME',
            'position': 'Dev',
            'startDate': '2024-01-15',
            'endDate': null,
          }
        ],
        'education': [],
        'currentCvId': 'd1',
      });
      expect(p.initials, 'JN');
      expect(p.location, 'Praha, CZ');
      expect(p.experiences.single.startDate, DateTime(2024, 1, 15));
      expect(p.experiences.single.endDate, isNull);
    });

    test('parses AI review payload', () {
      final r = CandidateCvReview.fromJson({
        'id': 'r1',
        'candidateId': 'u1',
        'documentId': 'd1',
        'documentKind': 'cv',
        'status': 'succeeded',
        'provider': 'gemini',
        'model': 'gemini-x',
        'promptVersion': 'v1',
        'score': 84,
        'result': {
          'summary': 'Dobré CV',
          'strengths': ['Struktura'],
          'improvements': ['Metriky'],
          'extractedSkills': ['Dart'],
          'sectionFeedback': [
            {'sectionName': 'Praxe', 'score': 70, 'feedback': 'OK'}
          ],
        },
        'errorMessage': null,
        'createdAt': '2026-11-01T10:00:00+00:00',
        'completedAt': '2026-11-01T10:00:20+00:00',
        'updatedAt': '2026-11-01T10:00:20+00:00',
      });
      expect(r.status, CvReviewStatus.succeeded);
      expect(r.score, 84);
      expect(r.result!.strengths, ['Struktura']);
      expect(r.result!.sectionFeedback.single.score, 70);
    });

    test('failed review has no result', () {
      final r = CandidateCvReview.fromJson({
        'id': 'r2',
        'documentId': 'd1',
        'status': 'failed',
        'provider': 'gemini',
        'model': 'm',
        'score': null,
        'result': null,
        'errorMessage': 'Timeout',
        'createdAt': '2026-11-01T10:00:00+00:00',
      });
      expect(r.status, CvReviewStatus.failed);
      expect(r.result, isNull);
      expect(r.errorMessage, 'Timeout');
    });
  });

  group('Chat & auth', () {
    test('chat message accepts content or legacy body', () {
      final base = {
        'id': 'm1',
        'conversationId': 'c1',
        'senderId': 'u1',
        'senderName': 'HR Eva',
        'sentAt': '2026-11-01T10:00:00+00:00',
      };
      expect(ChatMessage.fromJson({...base, 'content': 'Ahoj'}).content, 'Ahoj');
      expect(ChatMessage.fromJson({...base, 'body': 'Ahoj'}).content, 'Ahoj');
    });

    test('auth session survives a storage round trip', () {
      final session = AuthSession.fromJson({
        'accessToken': 'jwt',
        'expiresAt': '2099-01-01T00:00:00+00:00',
        'user': {
          'id': 'u1',
          'email': 'jan@example.cz',
          'firstName': 'Jan',
          'lastName': 'Novák',
          'role': 'candidate',
        },
      });
      final restored = AuthSession.fromJson(session.toJson());
      expect(restored.accessToken, 'jwt');
      expect(restored.isExpired, isFalse);
      expect(restored.user.isCandidate, isTrue);
      expect(restored.user.initials, 'JN');
    });
  });
}
