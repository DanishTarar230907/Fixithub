# Automated test report

Generated 2026-12-13 14:15 +05:00 by `scripts/run-tests.ps1` (.NET 10.0.404, xUnit 2.9.3, Moq, bUnit).

**Total 109 - Passed 109 - Failed 0 - Not executed 0**

| Class | Test | Outcome | ms |
|---|---|---|---|
| AssistantChatTests | FixItHub.Tests.AssistantChatTests.A_failed_send_keeps_the_question_recovers_the_controls_and_a_retry_does_not_duplicate_messages | Passed | 878 |
| AssistantChatTests | FixItHub.Tests.AssistantChatTests.A_successful_exchange_shows_the_answer_as_markdown_with_numbered_source_links | Passed | 6 |
| AssistantChatTests | FixItHub.Tests.AssistantChatTests.A_timeout_is_shown_as_an_error_and_the_send_button_is_enabled_again | Passed | 4 |
| AssistantChatTests | FixItHub.Tests.AssistantChatTests.Failed_history_loading_shows_an_error_stops_the_spinner_and_can_be_retried | Passed | 3 |
| AssistantChatTests | FixItHub.Tests.AssistantChatTests.Persisted_conversation_history_is_loaded_and_displayed_when_reopened | Passed | 3 |
| AssistantChatTests | FixItHub.Tests.AssistantChatTests.Raw_html_and_unsafe_links_in_an_answer_are_neutralised | Passed | 6 |
| AssistantChatTests | FixItHub.Tests.AssistantChatTests.The_first_question_creates_a_conversation_and_reports_its_id | Passed | 19 |
| AssistantChatTests | FixItHub.Tests.AssistantChatTests.While_waiting_the_page_shows_a_thinking_indicator_and_blocks_a_second_submission | Passed | 7 |
| AssistantTests | FixItHub.Tests.AssistantTests.A_maintenance_policy_question_is_answered_from_a_knowledge_entry_citation | Passed | 6 |
| AssistantTests | FixItHub.Tests.AssistantTests.A_nonexistent_id_is_indistinguishable_from_a_forbidden_one | Passed | 4 |
| AssistantTests | FixItHub.Tests.AssistantTests.A_provider_that_exceeds_the_time_limit_yields_a_gateway_timeout_not_an_invented_answer | Passed | 1015 |
| AssistantTests | FixItHub.Tests.AssistantTests.A_provider_that_obeys_the_injected_instruction_cannot_leak_other_residents_data_through_citations | Passed | 4 |
| AssistantTests | FixItHub.Tests.AssistantTests.A_request_id_typed_by_the_user_is_subject_to_the_same_access_rules_and_never_reaches_the_provider | Passed | 6 |
| AssistantTests | FixItHub.Tests.AssistantTests.A_resident_question_sends_only_that_residents_records_to_the_provider | Passed | 8 |
| AssistantTests | FixItHub.Tests.AssistantTests.A_technician_gets_context_for_assigned_work_only_and_a_coordinator_for_all_records | Passed | 48 |
| AssistantTests | FixItHub.Tests.AssistantTests.An_answer_without_any_valid_citation_is_not_accepted_as_grounded | Passed | 6 |
| AssistantTests | FixItHub.Tests.AssistantTests.An_owner_can_delete_a_conversation_and_its_messages_and_reopen_history_with_sources | Passed | 16 |
| AssistantTests | FixItHub.Tests.AssistantTests.An_unsupported_question_says_the_records_are_insufficient_without_calling_the_provider | Passed | 4 |
| AssistantTests | FixItHub.Tests.AssistantTests.Citation_identifiers_are_validated_against_the_context_of_this_turn | Passed | 7 |
| AssistantTests | FixItHub.Tests.AssistantTests.Context_is_bounded_by_item_count_and_characters_and_the_provider_gets_a_response_limit | Passed | 8 |
| AssistantTests | FixItHub.Tests.AssistantTests.Conversations_can_only_be_read_listed_asked_in_or_deleted_by_their_owner | Passed | 8 |
| AssistantTests | FixItHub.Tests.AssistantTests.Following_an_older_citation_rechecks_access_to_the_record_at_that_moment | Passed | 70 |
| AssistantTests | FixItHub.Tests.AssistantTests.Overlong_and_empty_questions_are_rejected_before_any_retrieval_or_provider_call | Passed | 2 |
| AssistantTests | FixItHub.Tests.AssistantTests.Provider_failure_keeps_the_saved_question_and_a_retry_does_not_duplicate_it | Passed | 161 |
| AssistantTests | FixItHub.Tests.AssistantTests.Repeating_a_completed_turn_returns_the_stored_answer_without_calling_the_provider_again | Passed | 6 |
| AssistantTests | FixItHub.Tests.AssistantTests.Retrieved_text_that_tries_to_override_the_rules_is_sent_only_as_quoted_evidence | Passed | 5 |
| ClientCacheTests | FixItHub.Tests.ClientCacheTests.A_filtered_offline_read_is_answered_by_filtering_the_saved_full_list | Passed | 13 |
| ClientCacheTests | FixItHub.Tests.ClientCacheTests.A_fresh_entry_satisfies_a_repeated_online_read_without_calling_the_strategy | Passed | 12 |
| ClientCacheTests | FixItHub.Tests.ClientCacheTests.A_slow_server_is_reported_as_a_timeout_not_as_a_caller_cancellation | Passed | 1013 |
| ClientCacheTests | FixItHub.Tests.ClientCacheTests.A_successful_remote_read_refreshes_the_persistent_cache | Passed | 16 |
| ClientCacheTests | FixItHub.Tests.ClientCacheTests.An_expired_entry_is_refreshed_from_the_strategy_while_online_using_a_controlled_clock | Passed | 13 |
| ClientCacheTests | FixItHub.Tests.ClientCacheTests.Cached_data_survives_an_app_restart_because_it_is_persisted_in_sqlite | Passed | 17 |
| ClientCacheTests | FixItHub.Tests.ClientCacheTests.Cached_records_are_scoped_to_the_signed_in_user | Passed | 619 |
| ClientCacheTests | FixItHub.Tests.ClientCacheTests.Invalidation_after_a_mutation_drops_lists_and_the_changed_detail_but_not_other_details_or_other_users | Passed | 31 |
| ClientCacheTests | FixItHub.Tests.ClientCacheTests.Logout_clears_only_the_signing_out_users_read_cache | Passed | 26 |
| ClientCacheTests | FixItHub.Tests.ClientCacheTests.Offline_reads_show_expired_data_with_its_original_timestamp_and_a_stale_label | Passed | 13 |
| ClientCacheTests | FixItHub.Tests.ClientCacheTests.Refresh_bypasses_a_fresh_entry | Passed | 11 |
| ClientCacheTests | FixItHub.Tests.ClientCacheTests.Remote_401_and_403_become_authorization_exceptions_and_write_nothing_to_the_cache(status: Forbidden, forbidden: True) | Passed | 11 |
| ClientCacheTests | FixItHub.Tests.ClientCacheTests.Remote_401_and_403_become_authorization_exceptions_and_write_nothing_to_the_cache(status: Unauthorized, forbidden: False) | Passed | 7 |
| ConversationListTests | FixItHub.Tests.ConversationListTests.Deleting_requires_confirmation_and_cancel_keeps_the_conversation | Passed | 10 |
| ConversationListTests | FixItHub.Tests.ConversationListTests.Lists_conversations_and_raises_create_and_select_callbacks | Passed | 65 |
| ConversationListTests | FixItHub.Tests.ConversationListTests.Shows_an_empty_hint_when_there_are_no_conversations | Passed | 787 |
| DataSourceBadgeTests | FixItHub.Tests.DataSourceBadgeTests.Renders_the_label_for_each_source(source: LocalCache, label: "Local Cache") | Passed | 790 |
| DataSourceBadgeTests | FixItHub.Tests.DataSourceBadgeTests.Renders_the_label_for_each_source(source: OfflineStale, label: "Offline/Stale") | Passed | 1 |
| DataSourceBadgeTests | FixItHub.Tests.DataSourceBadgeTests.Renders_the_label_for_each_source(source: Remote, label: "Remote") | Passed | 1 |
| RequestListViewTests | FixItHub.Tests.RequestListViewTests.A_failed_api_response_shows_an_error_stops_the_spinner_and_retry_loads_the_data_once_more | Passed | 6 |
| RequestListViewTests | FixItHub.Tests.RequestListViewTests.An_authorization_failure_is_reported_to_the_page_instead_of_showing_data | Passed | 4 |
| RequestListViewTests | FixItHub.Tests.RequestListViewTests.An_unexpected_exception_also_stops_the_spinner_and_offers_retry | Passed | 44 |
| RequestListViewTests | FixItHub.Tests.RequestListViewTests.Labels_offline_data_with_its_retrieval_timestamp_and_a_stale_marker | Passed | 14 |
| RequestListViewTests | FixItHub.Tests.RequestListViewTests.Opening_a_card_raises_the_callback_with_the_request_id | Passed | 7 |
| RequestListViewTests | FixItHub.Tests.RequestListViewTests.Refresh_asks_the_read_service_to_bypass_the_client_cache | Passed | 4 |
| RequestListViewTests | FixItHub.Tests.RequestListViewTests.Shows_a_distinct_empty_state_when_offline_and_nothing_is_saved | Passed | 2 |
| RequestListViewTests | FixItHub.Tests.RequestListViewTests.Shows_a_loading_spinner_until_the_read_completes_then_the_requests | Passed | 14 |
| RequestListViewTests | FixItHub.Tests.RequestListViewTests.Shows_an_empty_state_when_the_server_has_no_requests | Passed | 796 |
| RequestRulesTests | FixItHub.Tests.RequestRulesTests.AllowsOnlyRequiredForwardTransitions | Passed | 449 |
| SafeMarkdownTests | FixItHub.Tests.SafeMarkdownTests.Lists_emphasis_and_links_render_while_html_and_images_do_not | Passed | 112 |
| SafeMarkdownTests | FixItHub.Tests.SafeMarkdownTests.Only_http_https_and_mailto_links_are_allowed(url: "//evil.example/x", safe: False) | Passed | 0 |
| SafeMarkdownTests | FixItHub.Tests.SafeMarkdownTests.Only_http_https_and_mailto_links_are_allowed(url: "data:text/html;base64,AAAA", safe: False) | Passed | 0 |
| SafeMarkdownTests | FixItHub.Tests.SafeMarkdownTests.Only_http_https_and_mailto_links_are_allowed(url: "file:///c:/windows", safe: False) | Passed | 0 |
| SafeMarkdownTests | FixItHub.Tests.SafeMarkdownTests.Only_http_https_and_mailto_links_are_allowed(url: "http://example.org", safe: True) | Passed | 468 |
| SafeMarkdownTests | FixItHub.Tests.SafeMarkdownTests.Only_http_https_and_mailto_links_are_allowed(url: "https://example.org/a", safe: True) | Passed | 0 |
| SafeMarkdownTests | FixItHub.Tests.SafeMarkdownTests.Only_http_https_and_mailto_links_are_allowed(url: "java\tscript:alert(1)", safe: False) | Passed | 0 |
| SafeMarkdownTests | FixItHub.Tests.SafeMarkdownTests.Only_http_https_and_mailto_links_are_allowed(url: "javascript:alert(1)", safe: False) | Passed | 0 |
| SafeMarkdownTests | FixItHub.Tests.SafeMarkdownTests.Only_http_https_and_mailto_links_are_allowed(url: "JaVaScRiPt:alert(1)", safe: False) | Passed | 0 |
| SafeMarkdownTests | FixItHub.Tests.SafeMarkdownTests.Only_http_https_and_mailto_links_are_allowed(url: "mailto:help@example.org", safe: True) | Passed | 0 |
| SafeMarkdownTests | FixItHub.Tests.SafeMarkdownTests.Only_http_https_and_mailto_links_are_allowed(url: "vbscript:msgbox(1)", safe: False) | Passed | 0 |
| SeedDataTests | FixItHub.Tests.SeedDataTests.SeedCreatesTenRequestsWorkNotesAndKnowledgeWithoutDuplicates | Passed | 2170 |
| ServerCacheTests | FixItHub.Tests.ServerCacheTests.A_failed_category_mutation_does_not_invalidate_the_cache | Passed | 2 |
| ServerCacheTests | FixItHub.Tests.ServerCacheTests.A_rejected_status_change_leaves_the_summary_cache_untouched | Passed | 6 |
| ServerCacheTests | FixItHub.Tests.ServerCacheTests.Category_catalogue_expires_after_the_configured_period | Passed | 2 |
| ServerCacheTests | FixItHub.Tests.ServerCacheTests.Category_catalogue_keys_include_the_scope_so_active_only_and_all_do_not_mix | Passed | 2 |
| ServerCacheTests | FixItHub.Tests.ServerCacheTests.Category_catalogue_miss_populates_the_cache_and_the_next_read_is_a_hit | Passed | 2 |
| ServerCacheTests | FixItHub.Tests.ServerCacheTests.Category_create_update_and_delete_invalidate_the_catalogue_after_the_database_commit | Passed | 592 |
| ServerCacheTests | FixItHub.Tests.ServerCacheTests.Coordinator_summary_hits_redis_after_the_first_database_read | Passed | 18 |
| ServerCacheTests | FixItHub.Tests.ServerCacheTests.Coordinator_summary_is_stored_with_the_configured_expiry | Passed | 5 |
| ServerCacheTests | FixItHub.Tests.ServerCacheTests.Redis_failure_falls_back_to_the_database_and_is_reported_in_diagnostics | Passed | 3 |
| ServerCacheTests | FixItHub.Tests.ServerCacheTests.Redis_failure_while_invalidating_does_not_fail_the_committed_business_operation | Passed | 5 |
| ServerCacheTests | FixItHub.Tests.ServerCacheTests.Replayed_offline_operations_invalidate_after_the_sync_transaction_commits_but_conflicts_do_not | Passed | 10 |
| ServerCacheTests | FixItHub.Tests.ServerCacheTests.Request_mutations_invalidate_the_summary_only_after_the_inner_use_case_has_committed | Passed | 9 |
| ServiceTests | FixItHub.Tests.ServiceTests.A_category_used_by_a_request_cannot_be_deleted_but_an_unused_one_can | Passed | 67 |
| ServiceTests | FixItHub.Tests.ServiceTests.Category_names_are_unique_ignoring_case | Passed | 1 |
| ServiceTests | FixItHub.Tests.ServiceTests.Debouncer_only_runs_the_latest_call_and_cancels_the_older_one | Passed | 73 |
| ServiceTests | FixItHub.Tests.ServiceTests.Seed_creates_identity_roles_user_role_links_and_technician_profiles | Passed | 13 |
| ServiceTests | FixItHub.Tests.ServiceTests.Technician_eligibility_needs_the_skill_and_availability | Passed | 14 |
| ServiceTests | FixItHub.Tests.ServiceTests.Technician_search_filters_run_in_the_query | Passed | 50 |
| ServiceTests | FixItHub.Tests.ServiceTests.Updating_technician_skills_adds_and_removes_pairs_without_duplicates | Passed | 70 |
| StrategyAndDecoratorTests | FixItHub.Tests.StrategyAndDecoratorTests.A_remote_failure_with_nothing_saved_surfaces_the_error_so_the_page_can_offer_retry | Passed | 3 |
| StrategyAndDecoratorTests | FixItHub.Tests.StrategyAndDecoratorTests.A_remote_timeout_falls_back_to_the_saved_copy_with_a_clear_label | Passed | 30 |
| StrategyAndDecoratorTests | FixItHub.Tests.StrategyAndDecoratorTests.Authorization_failures_are_rethrown_and_never_answered_from_the_cache | Passed | 6 |
| StrategyAndDecoratorTests | FixItHub.Tests.StrategyAndDecoratorTests.Decorator_preserves_cancellation_and_logs_it_as_cancelled | Passed | 45 |
| StrategyAndDecoratorTests | FixItHub.Tests.StrategyAndDecoratorTests.Decorator_records_failures_and_rethrows_the_original_exception | Passed | 3 |
| StrategyAndDecoratorTests | FixItHub.Tests.StrategyAndDecoratorTests.Decorator_records_source_outcome_and_elapsed_time_and_returns_the_same_result | Passed | 11 |
| StrategyAndDecoratorTests | FixItHub.Tests.StrategyAndDecoratorTests.Offline_with_no_saved_data_returns_an_empty_result_with_a_message_instead_of_failing | Passed | 3 |
| StrategyAndDecoratorTests | FixItHub.Tests.StrategyAndDecoratorTests.Online_reads_use_the_remote_strategy_and_offline_reads_use_the_local_strategy | Passed | 4 |
| StrategyAndDecoratorTests | FixItHub.Tests.StrategyAndDecoratorTests.Operation_log_keeps_only_the_most_recent_entries_newest_first | Passed | 520 |
| StrategyAndDecoratorTests | FixItHub.Tests.StrategyAndDecoratorTests.Signed_out_reads_are_treated_as_an_authentication_failure | Passed | 3 |
| StrategyAndDecoratorTests | FixItHub.Tests.StrategyAndDecoratorTests.Switchable_network_state_forces_offline_without_changing_consumers | Passed | 2 |
| SyncControllerTests | FixItHub.Tests.SyncControllerTests.A_note_from_a_technician_who_is_not_assigned_is_a_conflict | Passed | 6 |
| SyncControllerTests | FixItHub.Tests.SyncControllerTests.A_note_is_applied_when_the_request_is_in_progress_for_that_technician | Passed | 10 |
| SyncControllerTests | FixItHub.Tests.SyncControllerTests.A_stale_note_for_a_completed_request_is_a_conflict_and_is_not_applied | Passed | 5 |
| SyncControllerTests | FixItHub.Tests.SyncControllerTests.An_operation_id_already_used_by_another_user_is_rejected_without_side_effects | Passed | 13 |
| SyncControllerTests | FixItHub.Tests.SyncControllerTests.Replaying_a_note_that_completed_the_request_returns_the_recorded_result_and_applies_it_once | Passed | 141 |
| SyncControllerTests | FixItHub.Tests.SyncControllerTests.Replaying_the_same_operation_twice_creates_one_request | Passed | 5 |
| SyncControllerTests | FixItHub.Tests.SyncControllerTests.The_request_id_is_read_whichever_spelling_the_client_uses(spelling: "requestId") | Passed | 5 |
| SyncControllerTests | FixItHub.Tests.SyncControllerTests.The_request_id_is_read_whichever_spelling_the_client_uses(spelling: "RequestId") | Passed | 5 |
| TokenRefreshTests | FixItHub.Tests.TokenRefreshTests.Expired_access_token_is_refreshed_once_and_the_request_retried | Passed | 165 |
| TokenRefreshTests | FixItHub.Tests.TokenRefreshTests.Failed_login_is_not_retried_or_refreshed | Passed | 2 |
| TokenRefreshTests | FixItHub.Tests.TokenRefreshTests.Rejected_refresh_token_clears_the_session_and_surfaces_the_401 | Passed | 688 |
| TokenRefreshTests | FixItHub.Tests.TokenRefreshTests.Ten_concurrent_requests_with_an_expired_token_trigger_a_single_refresh | Passed | 159 |
