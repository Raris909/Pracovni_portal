import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../../core/network/api_client.dart';
import '../../../core/network/list_page.dart';
import '../../../core/utils/formatters.dart';
import '../domain/candidate_profile_model.dart';
import '../domain/cv_review_model.dart';

String? _blankToNull(String? v) {
  final t = v?.trim();
  return (t == null || t.isEmpty) ? null : t;
}

class ProfileRepository {
  ProfileRepository(this._dio);

  final Dio _dio;

  // ---- Profile: GET/PUT /api/profile --------------------------------

  Future<CandidateProfile> getProfile() => apiCall(() async {
        final r = await _dio.get<Map<String, dynamic>>('/api/profile');
        return CandidateProfile.fromJson(r.data!);
      });

  Future<CandidateProfile> updateProfile({
    required String firstName,
    required String lastName,
    String? phone,
    String? headline,
    String? summary,
    String? city,
    String? countryCode,
    required List<String> skills,
  }) =>
      apiCall(() async {
        final r = await _dio.put<Map<String, dynamic>>('/api/profile', data: {
          'firstName': firstName.trim(),
          'lastName': lastName.trim(),
          'phone': _blankToNull(phone),
          'headline': _blankToNull(headline),
          'summary': _blankToNull(summary),
          'city': _blankToNull(city),
          'countryCode': _blankToNull(countryCode),
          'skills': skills,
        });
        return CandidateProfile.fromJson(r.data!);
      });

  // ---- Experiences ------------------------------------------------------

  Map<String, dynamic> _experienceBody(
          String employer, String position, String? description, DateTime start, DateTime? end) =>
      {
        'employer': employer.trim(),
        'position': position.trim(),
        'description': _blankToNull(description),
        'startDate': toApiDate(start),
        'endDate': end == null ? null : toApiDate(end),
      };

  Future<void> saveExperience({
    String? id,
    required String employer,
    required String position,
    String? description,
    required DateTime startDate,
    DateTime? endDate,
  }) =>
      apiCall(() async {
        final body = _experienceBody(employer, position, description, startDate, endDate);
        if (id == null) {
          await _dio.post('/api/profile/experiences', data: body);
        } else {
          await _dio.put('/api/profile/experiences/$id', data: body);
        }
      });

  Future<void> deleteExperience(String id) =>
      apiCall(() => _dio.delete('/api/profile/experiences/$id'));

  // ---- Education --------------------------------------------------------

  Future<void> saveEducation({
    String? id,
    required String school,
    String? fieldOfStudy,
    String? degree,
    required DateTime startDate,
    DateTime? endDate,
  }) =>
      apiCall(() async {
        final body = {
          'school': school.trim(),
          'fieldOfStudy': _blankToNull(fieldOfStudy),
          'degree': _blankToNull(degree),
          'startDate': toApiDate(startDate),
          'endDate': endDate == null ? null : toApiDate(endDate),
        };
        if (id == null) {
          await _dio.post('/api/profile/education', data: body);
        } else {
          await _dio.put('/api/profile/education/$id', data: body);
        }
      });

  Future<void> deleteEducation(String id) =>
      apiCall(() => _dio.delete('/api/profile/education/$id'));

  // ---- CV documents: /api/profile/cv ------------------------------------

  /// `GET /api/profile/cv/history`
  Future<List<CandidateDocument>> getDocuments({int offset = 0}) => apiCall(() async {
        final r = await _dio.get<List<dynamic>>('/api/profile/cv/history',
            queryParameters: {...ListPage.query(offset), 'currentFirst': true});
        return r.data!
            .map((e) => CandidateDocument.fromJson(e as Map<String, dynamic>))
            .toList();
      });

  /// `POST /api/profile/cv` (multipart `file`, `.pdf`/`.docx`, max 10 MB).
  Future<CandidateDocument> uploadCv({
    required String filename,
    String? path,
    List<int>? bytes,
    bool setAsCurrent = true,
  }) =>
      apiCall(() async {
        final MultipartFile file;
        if (path != null) {
          file = await MultipartFile.fromFile(path, filename: filename);
        } else if (bytes != null) {
          file = MultipartFile.fromBytes(bytes, filename: filename);
        } else {
          throw const ApiException('Soubor se nepodařilo načíst.');
        }
        final r = await _dio.post<Map<String, dynamic>>(
          '/api/profile/cv',
          queryParameters: {'setAsCurrent': setAsCurrent},
          data: FormData.fromMap({'file': file}),
          options: Options(sendTimeout: const Duration(minutes: 2)),
        );
        return CandidateDocument.fromJson(r.data!);
      });

  /// `PUT /api/profile/cv/current`
  Future<void> setCurrentCv(String documentId) => apiCall(
      () => _dio.put('/api/profile/cv/current', data: {'documentId': documentId}));

  // ---- AI CV reviews: /api/profile/cv/reviews -----------------------

  Future<List<CvReviewSummary>> getReviews({int offset = 0}) => apiCall(() async {
        final r = await _dio.get<List<dynamic>>('/api/profile/cv/reviews',
            queryParameters: ListPage.query(offset));
        return r.data!
            .map((e) => CvReviewSummary.fromJson(e as Map<String, dynamic>))
            .toList();
      });

  Future<CandidateCvReview> getReview(String id) => apiCall(() async {
        final r = await _dio.get<Map<String, dynamic>>('/api/profile/cv/reviews/$id');
        return CandidateCvReview.fromJson(r.data!);
      });

  /// `POST /api/profile/cv/reviews` – the server calls the AI synchronously and
  /// returns the finished review (status `succeeded` or `failed`), which can take a while.
  Future<CandidateCvReview> createReview({String? documentId}) => apiCall(() async {
        final r = await _dio.post<Map<String, dynamic>>(
          '/api/profile/cv/reviews',
          data: documentId == null ? null : {'documentId': documentId},
          options: Options(
            receiveTimeout: const Duration(minutes: 3),
            contentType: Headers.jsonContentType,
          ),
        );
        return CandidateCvReview.fromJson(r.data!);
      });
}

final profileRepositoryProvider =
    Provider<ProfileRepository>((ref) => ProfileRepository(ref.watch(dioProvider)));

final profileProvider = FutureProvider.autoDispose<CandidateProfile>(
    (ref) => ref.watch(profileRepositoryProvider).getProfile());

final documentsProvider = FutureProvider.autoDispose.family<ListPage<CandidateDocument>, int>(
    (ref, offset) async => ListPage(await ref.watch(profileRepositoryProvider).getDocuments(offset: offset)));

final cvReviewsProvider = FutureProvider.autoDispose.family<ListPage<CvReviewSummary>, int>(
    (ref, offset) async => ListPage(await ref.watch(profileRepositoryProvider).getReviews(offset: offset)));

final cvReviewDetailProvider = FutureProvider.autoDispose.family<CandidateCvReview, String>(
    (ref, id) => ref.watch(profileRepositoryProvider).getReview(id));
