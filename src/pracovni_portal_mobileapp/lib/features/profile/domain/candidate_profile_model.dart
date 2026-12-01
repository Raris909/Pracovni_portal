DateTime _date(Object? v) => DateTime.parse(v as String);
DateTime? _dateOrNull(Object? v) => v == null ? null : DateTime.parse(v as String);

/// `GET /api/profiles/me` (`CandidateProfileResponse`).
class CandidateProfile {
  const CandidateProfile({
    required this.userId,
    required this.email,
    required this.firstName,
    required this.lastName,
    this.phone,
    this.headline,
    this.summary,
    this.city,
    this.countryCode,
    this.skills = const [],
    this.experiences = const [],
    this.education = const [],
    this.currentCvId,
  });

  final String userId;
  final String email;
  final String firstName;
  final String lastName;
  final String? phone;
  final String? headline;
  final String? summary;
  final String? city;
  final String? countryCode;
  final List<String> skills;
  final List<CandidateExperience> experiences;
  final List<CandidateEducation> education;
  final String? currentCvId;

  String get fullName => '$firstName $lastName'.trim();

  String get initials =>
      ((firstName.isNotEmpty ? firstName[0] : '') + (lastName.isNotEmpty ? lastName[0] : ''))
          .toUpperCase();

  String? get location {
    final parts = [city, countryCode].where((e) => e != null && e.isNotEmpty).toList();
    return parts.isEmpty ? null : parts.join(', ');
  }

  factory CandidateProfile.fromJson(Map<String, dynamic> json) => CandidateProfile(
        userId: json['userId'] as String,
        email: json['email'] as String,
        firstName: json['firstName'] as String,
        lastName: json['lastName'] as String,
        phone: json['phone'] as String?,
        headline: json['headline'] as String?,
        summary: json['summary'] as String?,
        city: json['city'] as String?,
        countryCode: json['countryCode'] as String?,
        skills: (json['skills'] as List<dynamic>? ?? []).map((e) => e as String).toList(),
        experiences: (json['experiences'] as List<dynamic>? ?? [])
            .map((e) => CandidateExperience.fromJson(e as Map<String, dynamic>))
            .toList(),
        education: (json['education'] as List<dynamic>? ?? [])
            .map((e) => CandidateEducation.fromJson(e as Map<String, dynamic>))
            .toList(),
        currentCvId: json['currentCvId'] as String?,
      );
}

class CandidateExperience {
  const CandidateExperience({
    required this.id,
    required this.employer,
    required this.position,
    required this.startDate,
    this.description,
    this.endDate,
  });

  final String id;
  final String employer;
  final String position;
  final String? description;
  final DateTime startDate;
  final DateTime? endDate;

  factory CandidateExperience.fromJson(Map<String, dynamic> json) => CandidateExperience(
        id: json['id'] as String,
        employer: json['employer'] as String,
        position: json['position'] as String,
        description: json['description'] as String?,
        startDate: _date(json['startDate']),
        endDate: _dateOrNull(json['endDate']),
      );
}

class CandidateEducation {
  const CandidateEducation({
    required this.id,
    required this.school,
    required this.startDate,
    this.fieldOfStudy,
    this.degree,
    this.endDate,
  });

  final String id;
  final String school;
  final String? fieldOfStudy;
  final String? degree;
  final DateTime startDate;
  final DateTime? endDate;

  factory CandidateEducation.fromJson(Map<String, dynamic> json) => CandidateEducation(
        id: json['id'] as String,
        school: json['school'] as String,
        fieldOfStudy: json['fieldOfStudy'] as String?,
        degree: json['degree'] as String?,
        startDate: _date(json['startDate']),
        endDate: _dateOrNull(json['endDate']),
      );
}

/// `CandidateDocumentResponse` (CV history, `GET /api/profile/cv/history`).
class CandidateDocument {
  const CandidateDocument({
    required this.id,
    required this.kind,
    required this.originalFilename,
    required this.mimeType,
    required this.sizeBytes,
    required this.isCurrentCv,
    required this.createdAt,
  });

  final String id;
  final String kind;
  final String originalFilename;
  final String mimeType;
  final int sizeBytes;
  final bool isCurrentCv;
  final DateTime createdAt;

  bool get isCv => kind == 'cv';

  factory CandidateDocument.fromJson(Map<String, dynamic> json) => CandidateDocument(
        id: json['id'] as String,
        kind: json['kind'] as String,
        originalFilename: json['originalFilename'] as String,
        mimeType: json['mimeType'] as String,
        sizeBytes: (json['sizeBytes'] as num).toInt(),
        isCurrentCv: json['isCurrentCv'] as bool? ?? false,
        createdAt: _date(json['createdAt']),
      );
}
