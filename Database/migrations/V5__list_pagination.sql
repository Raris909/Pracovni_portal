SET LOCAL search_path = portal, public;

CREATE INDEX applications_company_page_idx ON applications (company_id, submitted_at DESC, id DESC);
CREATE INDEX applications_job_page_idx ON applications (company_id, job_offer_id, submitted_at DESC, id DESC);
CREATE INDEX candidate_documents_page_idx ON candidate_documents (candidate_id, created_at DESC, id DESC);
CREATE INDEX applications_candidate_page_idx ON applications (candidate_id, submitted_at DESC, id DESC);
CREATE INDEX candidate_cv_reviews_page_idx ON candidate_cv_reviews (candidate_id, created_at DESC, id DESC);
CREATE INDEX application_cv_reviews_page_idx ON application_cv_reviews (application_id, created_at DESC, id DESC);

DROP INDEX applications_candidate_idx, candidate_documents_candidate_idx,
    candidate_cv_reviews_candidate_idx, application_cv_reviews_application_idx;
