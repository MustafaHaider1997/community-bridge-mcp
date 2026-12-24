-- Synthetic data only.
INSERT INTO nonprofits (id, name) VALUES
    ('bridge', 'Community Bridge'),
    ('harbor', 'Harbor Relief');

INSERT INTO staff (id, nonprofit_id, name, role) VALUES
    ('bridge-caseworker', 'bridge', 'Bridge Case Worker',     'CaseWorker'),
    ('bridge-manager',    'bridge', 'Bridge Program Manager', 'ProgramManager'),
    ('bridge-finance',    'bridge', 'Bridge Finance',         'Finance'),
    ('harbor-caseworker', 'harbor', 'Harbor Case Worker',     'CaseWorker'),
    ('harbor-manager',    'harbor', 'Harbor Program Manager', 'ProgramManager'),
    ('harbor-finance',    'harbor', 'Harbor Finance',         'Finance');

INSERT INTO participants (id, nonprofit_id, name) VALUES
    ('bridge-participant-1', 'bridge', 'Test Participant A'),
    ('bridge-participant-2', 'bridge', 'Test Participant B'),
    ('bridge-participant-3', 'bridge', 'Test Participant C'),
    ('harbor-participant-1', 'harbor', 'Test Participant D'),
    ('harbor-participant-2', 'harbor', 'Test Participant E');

INSERT INTO funds (id, nonprofit_id, name, allocation_cents) VALUES
    ('bridge-general',   'bridge', 'General Assistance', 1000000),
    ('bridge-utilities', 'bridge', 'Utilities',            50000),
    ('harbor-housing',   'harbor', 'Housing',             500000);
