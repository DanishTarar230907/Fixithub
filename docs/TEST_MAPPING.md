# Requirement → test-name mapping

Run everything with `./scripts/run-tests.ps1`; the result (109 tests, all passing) is in [TEST_REPORT.md](TEST_REPORT.md).
Test classes are in `FixItHub.Tests/`. Mocks: Moq for repositories/providers/caches/network state/HTTP; `FakeTimeProvider` for time; SQLite (in-memory/temp file) instead of PostgreSQL; bUnit for Razor.

## 4 – Application-service tests (required ≥ 12; delivered 60+ in these areas)
| Required coverage | Tests (class → name) |
|---|---|
| Online/offline strategy selection | `StrategyAndDecoratorTests` → `Online_reads_use_the_remote_strategy_and_offline_reads_use_the_local_strategy`; `Switchable_network_state_forces_offline_without_changing_consumers` |
| Unavailable local data | `Offline_with_no_saved_data_returns_an_empty_result_with_a_message_instead_of_failing`; `ClientCacheTests` → `Cached_records_are_scoped_to_the_signed_in_user` |
| Timeout / failure fallback, auth failure | `A_remote_timeout_falls_back_to_the_saved_copy_with_a_clear_label`; `A_remote_failure_with_nothing_saved_surfaces_the_error_so_the_page_can_offer_retry`; `Authorization_failures_are_rethrown_and_never_answered_from_the_cache`; `Signed_out_reads_are_treated_as_an_authentication_failure`; `Remote_401_and_403_become_authorization_exceptions_and_write_nothing_to_the_cache`; `A_slow_server_is_reported_as_a_timeout_not_as_a_caller_cancellation` |
| Decorator success / failure / cancellation | `Decorator_records_source_outcome_and_elapsed_time_and_returns_the_same_result`; `Decorator_records_failures_and_rethrows_the_original_exception`; `Decorator_preserves_cancellation_and_logs_it_as_cancelled`; `Operation_log_keeps_only_the_most_recent_entries_newest_first` |
| Cache hit / miss / expiry (client) | `ClientCacheTests` → `A_fresh_entry_satisfies_a_repeated_online_read_without_calling_the_strategy`; `An_expired_entry_is_refreshed_from_the_strategy_while_online_using_a_controlled_clock`; `Refresh_bypasses_a_fresh_entry`; `Offline_reads_show_expired_data_with_its_original_timestamp_and_a_stale_label`; `Cached_data_survives_an_app_restart_because_it_is_persisted_in_sqlite`; `A_successful_remote_read_refreshes_the_persistent_cache`; `A_filtered_offline_read_is_answered_by_filtering_the_saved_full_list` |
| Cache hit / miss / expiry (server) | `ServerCacheTests` → `Category_catalogue_miss_populates_the_cache_and_the_next_read_is_a_hit`; `Category_catalogue_keys_include_the_scope_so_active_only_and_all_do_not_mix`; `Category_catalogue_expires_after_the_configured_period`; `Coordinator_summary_hits_redis_after_the_first_database_read`; `Coordinator_summary_is_stored_with_the_configured_expiry` |
| Update / delete invalidation | `ServerCacheTests` → `Category_create_update_and_delete_invalidate_the_catalogue_after_the_database_commit`; `A_failed_category_mutation_does_not_invalidate_the_cache`; `Request_mutations_invalidate_the_summary_only_after_the_inner_use_case_has_committed`; `A_rejected_status_change_leaves_the_summary_cache_untouched`; `Replayed_offline_operations_invalidate_after_the_sync_transaction_commits_but_conflicts_do_not`; `ClientCacheTests` → `Invalidation_after_a_mutation_drops_lists_and_the_changed_detail_but_not_other_details_or_other_users`; `Logout_clears_only_the_signing_out_users_read_cache` |
| Redis fallback | `Redis_failure_falls_back_to_the_database_and_is_reported_in_diagnostics`; `Redis_failure_while_invalidating_does_not_fail_the_committed_business_operation` |
| Authorized AI context retrieval | `AssistantTests` → `A_resident_question_sends_only_that_residents_records_to_the_provider`; `A_technician_gets_context_for_assigned_work_only_and_a_coordinator_for_all_records`; `A_request_id_typed_by_the_user_is_subject_to_the_same_access_rules_and_never_reaches_the_provider`; `A_nonexistent_id_is_indistinguishable_from_a_forbidden_one`; `Following_an_older_citation_rechecks_access_to_the_record_at_that_moment` |
| Unsupported questions / grounding | `An_unsupported_question_says_the_records_are_insufficient_without_calling_the_provider`; `A_maintenance_policy_question_is_answered_from_a_knowledge_entry_citation`; `Citation_identifiers_are_validated_against_the_context_of_this_turn`; `An_answer_without_any_valid_citation_is_not_accepted_as_grounded` |
| Conversation ownership & history | `Conversations_can_only_be_read_listed_asked_in_or_deleted_by_their_owner`; `An_owner_can_delete_a_conversation_and_its_messages_and_reopen_history_with_sources` |
| Prompt injection / unauthorized data never reaches provider | `Retrieved_text_that_tries_to_override_the_rules_is_sent_only_as_quoted_evidence`; `A_provider_that_obeys_the_injected_instruction_cannot_leak_other_residents_data_through_citations`; (the two "never reaches the provider" tests above use `Times.Never`) |
| Bounds, failure, retry, idempotency | `Overlong_and_empty_questions_are_rejected_before_any_retrieval_or_provider_call`; `Context_is_bounded_by_item_count_and_characters_and_the_provider_gets_a_response_limit`; `Provider_failure_keeps_the_saved_question_and_a_retry_does_not_duplicate_it`; `Repeating_a_completed_turn_returns_the_stored_answer_without_calling_the_provider_again`; `A_provider_that_exceeds_the_time_limit_yields_a_gateway_timeout_not_an_invented_answer` |
| Seed data | `SeedDataTests` → `SeedCreatesTenRequestsWorkNotesAndKnowledgeWithoutDuplicates` |
| Assignment 1 regression (workflow, sync, tokens, Identity) | `ServiceTests`, `SyncControllerTests`, `TokenRefreshTests`, `UnitTest1` (unchanged behaviour; all still pass on the new model) |

## 4 – Razor component tests (required ≥ 6; delivered 24 incl. theory cases)
| Required coverage | Tests (`ComponentTests.cs`) |
|---|---|
| Loading state | `RequestListViewTests` → `Shows_a_loading_spinner_until_the_read_completes_then_the_requests` |
| Empty states | `Shows_an_empty_state_when_the_server_has_no_requests`; `Shows_a_distinct_empty_state_when_offline_and_nothing_is_saved`; `ConversationListTests` → `Shows_an_empty_hint_when_there_are_no_conversations` |
| Offline-source labels | `Labels_offline_data_with_its_retrieval_timestamp_and_a_stale_marker`; `DataSourceBadgeTests` → `Renders_the_label_for_each_source` (Remote / Local Cache / Offline/Stale) |
| Failed API response + retry action | `A_failed_api_response_shows_an_error_stops_the_spinner_and_retry_loads_the_data_once_more`; `An_unexpected_exception_also_stops_the_spinner_and_offers_retry`; `AssistantChatTests` → `Failed_history_loading_shows_an_error_stops_the_spinner_and_can_be_retried` |
| Spinner stops after failure / controls recover | same tests as above + `A_timeout_is_shown_as_an_error_and_the_send_button_is_enabled_again`; `A_failed_send_keeps_the_question_recovers_the_controls_and_a_retry_does_not_duplicate_messages` |
| Successful chat exchange with citations | `A_successful_exchange_shows_the_answer_as_markdown_with_numbered_source_links` |
| Persisted chat-history display | `Persisted_conversation_history_is_loaded_and_displayed_when_reopened` |
| Retry must not duplicate messages | `A_failed_send_keeps_the_question_recovers_the_controls_and_a_retry_does_not_duplicate_messages` (same `ClientMessageId` on both attempts, one question bubble, one answer) |
| Responsiveness while waiting | `While_waiting_the_page_shows_a_thinking_indicator_and_blocks_a_second_submission` |
| Refresh bypasses the cache; auth failure → login flow | `Refresh_asks_the_read_service_to_bypass_the_client_cache`; `An_authorization_failure_is_reported_to_the_page_instead_of_showing_data` |
| Safe Markdown (no raw HTML / unsafe schemes) | `Raw_html_and_unsafe_links_in_an_answer_are_neutralised`; `SafeMarkdownTests` (11 cases) |
| Conversation create / reopen / delete | `The_first_question_creates_a_conversation_and_reports_its_id`; `Lists_conversations_and_raises_create_and_select_callbacks`; `Deleting_requires_confirmation_and_cancel_keeps_the_conversation` |

## Not covered by automated tests (demonstrated separately)
Real PostgreSQL/Redis/provider integration, HTTPS in the container, MAUI-host-only code (`OfflineStore` uses MAUI `Preferences`, platform adapters) – see `DEMO_SCENARIOS.md`.
