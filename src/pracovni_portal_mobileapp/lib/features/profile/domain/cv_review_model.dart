enum CvReviewStatus {
  queued('queued'),
  processing('processing'),
  succeeded('succeeded'),
  failed('failed');

  const CvReviewStatus(this.apiValue);
  final String apiValue;

  static CvReviewStatus parse(String? value) => CvReviewStatus.values
      .firstWhere((e) => e.apiValue == value, orElse: () => CvReviewStatus.failed);
}

List<String> _strings(Object? v) =>
    (v as List<dynamic>? ?? const []).map((e) => e.toString()).toList();

class CvSectionFeedback {
  const CvSectionFeedback({required this.sectionName, required this.feedback, this.score});

  final String sectionName;
  final String feedback;
  final int? score;

  factory CvSectionFeedback.fromJson(Map<String, dynamic> json) => CvSectionFeedback(
        sectionName: json['sectionName'] as String,
        feedback: json['feedback'] as String,
        score: (json['score'] as num?)?.toInt(),
      );
}

/// `CandidateCvReviewResultPayload` – the structured AI output.
class CvReviewResult {
  const CvReviewResult({
    required this.summary,
    this.strengths = const [],
    this.improvements = const [],
    this.extractedSkills = const [],
    this.sectionFeedback = const [],
  });

  final String summary;
  final List<String> strengths;
  final List<String> improvements;
  final List<String> extractedSkills;
  final List<CvSectionFeedback> sectionFeedback;

  factory CvReviewResult.fromJson(Map<String, dynamic> json) => CvReviewResult(
        summary: (json['summary'] as String?) ?? '',
        strengths: _strings(json['strengths']),
        improvements: _strings(json['improvements']),
        extractedSkills: _strings(json['extractedSkills']),
        sectionFeedback: (json['sectionFeedback'] as List<dynamic>? ?? const [])
            .map((e) => CvSectionFeedback.fromJson(e as Map<String, dynamic>))
            .toList(),
      );
}

/// `CandidateCvReviewSummaryResponse` – list item.
class CvReviewSummary {
  const CvReviewSummary({
    required this.id,
    required this.documentId,
    required this.status,
    required this.createdAt,
    this.score,
    this.completedAt,
  });

  final String id;
  final String documentId;
  final CvReviewStatus status;
  final int? score;
  final DateTime createdAt;
  final DateTime? completedAt;

  factory CvReviewSummary.fromJson(Map<String, dynamic> json) => CvReviewSummary(
        id: json['id'] as String,
        documentId: json['documentId'] as String,
        status: CvReviewStatus.parse(json['status'] as String?),
        score: (json['score'] as num?)?.toInt(),
        createdAt: DateTime.parse(json['createdAt'] as String),
        completedAt:
            json['completedAt'] == null ? null : DateTime.parse(json['completedAt'] as String),
      );
}

/// `CandidateCvReviewResponse` – full review.
class CandidateCvReview {
  const CandidateCvReview({
    required this.id,
    required this.documentId,
    required this.status,
    required this.provider,
    required this.model,
    required this.createdAt,
    this.score,
    this.result,
    this.errorMessage,
    this.completedAt,
  });

  final String id;
  final String documentId;
  final CvReviewStatus status;
  final String provider;
  final String model;
  final int? score;
  final CvReviewResult? result;
  final String? errorMessage;
  final DateTime createdAt;
  final DateTime? completedAt;

  factory CandidateCvReview.fromJson(Map<String, dynamic> json) => CandidateCvReview(
        id: json['id'] as String,
        documentId: json['documentId'] as String,
        status: CvReviewStatus.parse(json['status'] as String?),
        provider: (json['provider'] as String?) ?? '',
        model: (json['model'] as String?) ?? '',
        score: (json['score'] as num?)?.toInt(),
        result: json['result'] == null
            ? null
            : CvReviewResult.fromJson(json['result'] as Map<String, dynamic>),
        errorMessage: json['errorMessage'] as String?,
        createdAt: DateTime.parse(json['createdAt'] as String),
        completedAt:
            json['completedAt'] == null ? null : DateTime.parse(json['completedAt'] as String),
      );
}
