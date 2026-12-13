import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../../core/network/api_client.dart';
import '../../../core/network/list_page.dart';
import '../domain/application_model.dart';

class ApplicationRepository {
  ApplicationRepository(this._dio);

  final Dio _dio;

  /// `GET /api/applications` (newest first).
  Future<List<ApplicationSummary>> getMyApplications({int offset = 0, ApplicationStatus? status, String? jobOfferId}) => apiCall(() async {
        final r = await _dio.get<List<dynamic>>('/api/applications', queryParameters: {
          ...ListPage.query(offset),
          if (status != null) 'status': status.apiValue,
          if (jobOfferId != null) 'jobOfferId': jobOfferId,
          if (jobOfferId != null) 'limit': 1,
        });
        return r.data!
            .map((e) => ApplicationSummary.fromJson(e as Map<String, dynamic>))
            .toList();
      });

  /// `GET /api/applications/{id}`
  Future<ApplicationDetail> getApplication(String id) => apiCall(() async {
        final r = await _dio.get<Map<String, dynamic>>('/api/applications/$id');
        return ApplicationDetail.fromJson(r.data!);
      });

  /// `POST /api/jobs/{jobOfferId}/applications`
  ///
  /// Returns the new application id. Without [documentIds] the server attaches the current CV.
  Future<String> submitApplication({
    required String jobOfferId,
    String? coverMessage,
    List<String>? documentIds,
  }) =>
      apiCall(() async {
        final trimmed = coverMessage?.trim();
        final r = await _dio.post<Map<String, dynamic>>(
          '/api/jobs/$jobOfferId/applications',
          data: {
            'coverMessage': (trimmed == null || trimmed.isEmpty) ? null : trimmed,
            'documentIds': documentIds,
          },
        );
        return r.data!['id'] as String;
      });

  // ---- Interview booking: /api/applications/{app}/stages/{stage} ---------

  Future<InterviewOverview> getInterviewOverview(String applicationId, String stageId) =>
      apiCall(() async {
        final base = '/api/applications/$applicationId/stages/$stageId';
        final results = await Future.wait([
          _dio.get<List<dynamic>>('$base/slots'),
          _dio.get<List<dynamic>>('$base/bookings'),
        ]);
        final slots = results[0]
            .data!
            .map((e) => InterviewSlot.fromJson(e as Map<String, dynamic>))
            .toList()
          ..sort((a, b) => a.startsAt.compareTo(b.startsAt));
        final bookings = results[1]
            .data!
            .map((e) => InterviewBooking.fromJson(e as Map<String, dynamic>))
            .toList()
          ..sort((a, b) => b.startsAt.compareTo(a.startsAt));
        return InterviewOverview(slots: slots, bookings: bookings);
      });

  Future<void> bookSlot(String applicationId, String stageId, String slotId) => apiCall(() =>
      _dio.post('/api/applications/$applicationId/stages/$stageId/bookings',
          data: {'slotId': slotId}));

  Future<void> cancelBooking(String applicationId, String stageId, String bookingId) => apiCall(
      () => _dio.delete('/api/applications/$applicationId/stages/$stageId/bookings/$bookingId'));
}

final applicationRepositoryProvider =
    Provider<ApplicationRepository>((ref) => ApplicationRepository(ref.watch(dioProvider)));

final myApplicationsProvider = FutureProvider.autoDispose
    .family<ListPage<ApplicationSummary>, (int, ApplicationStatus?)>((ref, key) async =>
        ListPage(await ref.watch(applicationRepositoryProvider)
            .getMyApplications(offset: key.$1, status: key.$2)));

final jobApplicationProvider = FutureProvider.autoDispose
    .family<ApplicationSummary?, String>((ref, id) async =>
        (await ref.watch(applicationRepositoryProvider)
            .getMyApplications(jobOfferId: id)).firstOrNull);

final applicationDetailProvider = FutureProvider.autoDispose.family<ApplicationDetail, String>(
    (ref, id) => ref.watch(applicationRepositoryProvider).getApplication(id));

/// Family key is `(applicationId, stageId)`.
final interviewOverviewProvider =
    FutureProvider.autoDispose.family<InterviewOverview, (String, String)>((ref, key) =>
        ref.watch(applicationRepositoryProvider).getInterviewOverview(key.$1, key.$2));
