// A made-up workspace for the AI work screen (/ai-work.html): repositories next to TASK, and issues
// in every state the screen tells apart. The keys are issues of the sample Jira (FakeJiraClient.Work.cs),
// so their statuses show too. Written anew before each run; nothing here comes from a real project.
const fs = require('fs');
const path = require('path');
const { execFileSync } = require('child_process');

const HASH = 'a1b2c3d4'.repeat(8);
const ROW = '| Status | Confirm | User response / note |\n|---|---|---|\n';

function log(source, steps, { changed = 'None.', commands = [], hash = '' } = {}) {
  const names = ['Workspace', 'Intake', 'Impact analysis', 'Planning and Scope Lock', 'Implementation', 'Verification and handover'];
  return `# Execution Log\n\n## Source Scope\n\n- Source scope: ${source}\n\n## Workflow Status\n\n| Step | Status | Completed at | Result |\n|---|---|---|---|\n`
    + names.map((name, n) => `| ${n} - ${name} | ${steps[n]} | 2026-01-0${n + 1} 09:00 | ${n === 3 ? 'Đã lập kế hoạch' : ''} |`).join('\n')
    + `\n\n## Scope And Changes\n\n- Actual changed files: ${changed}\n- Decision Record confirmation hash: ${hash ? '`' + hash + '`' : 'Not available.'}\n\n## Commands And Verification\n\n| Stage | Command | Exit code | Status | Notes |\n|---|---|---|---|---|\n`
    + commands.map((c) => `| ${c.join(' | ')} |`).join('\n') + '\n';
}

// The eight steps write the same files with a table of their own.
function logOfEight(source, steps, result) {
  const names = ['Intake', 'Analysis', 'Business questions', 'Direction', 'Code', 'Verification', 'Manual test', 'Handover'];
  return `# Execution Log\n\n## Source Scope\n\n- Workflow: 8-step\n- Source scope: ${source}\n\n## Workflow Status\n\n| Step | Status | Completed at | Result |\n|---|---|---|---|\n`
    + names.map((name, n) => `| ${n + 1} - ${name} | ${steps[n] || 'Pending'} | | ${steps[n] === 'Blocked' ? result : ''} |`).join('\n') + '\n';
}

const requirement = (title, source) => `# Requirement\n\n## Metadata\n\n- Task name: ${title}\n- Source scope: ${source}\n\n## Acceptance Criteria\n\n| ID | Status | Expected behavior | Source |\n|---|---|---|---|\n| AC-01 | Confirmed | Nút \`Xuất Excel\` ra đúng mẫu của trường | Jira description |\n| AC-02 | Confirmed | Trường khác vẫn chạy như cũ | User |\n`;

const decision = (id, topic, row, question = 'Khi chọn nhiều nhóm, STT chạy lại từ 1 ở mỗi nhóm hay chạy liên tục hết danh sách?') =>
  `#### ${id} - ${topic}\n\n- Exact question: ${question}\n- Proposed/default: Chạy lại từ 1 ở mỗi nhóm, để số cuối bằng số người của nhóm đó.\n- Required: Yes.\n- Evidence: File mẫu của trường chỉ có một nhóm nên không cho biết.\n\n${ROW}${row}\n\n`;

function plan(decisions, locked) {
  return `# Analysis And Plan\n\n## Implementation Preview\n\n- Target screen/form/popup: popup \`DANH SÁCH THI\`\n\n| Action | Repository | File/DB object | Form/Class | Method/Block | Intended change | AC | Decision dependency |\n|---|---|---|---|---|---|---|---|\n`
    + '| Will change | app | `Forms\\ExportForm.cs` | `ExportForm` | `Export()` | Gọi hàm xuất mẫu riêng cho trường | AC-01 | None |\n'
    + '| Will change | app | `Forms\\Search.cs` | `Search` | `Load()` | Giữ tên đợt thi lúc tìm kiếm | AC-01 | None |\n'
    + '| Read-only | app | `Common\\Engine.cs` | - | - | Dùng lại, không sửa | - | - |\n\n'
    + `## Decision Record\n\n### Decision Questions\n\n${decisions.join('')}`
    + (locked ? '## Scope Lock\n\n### Allowed Changes\n\n| Repository path | Symbol/function/DB object | Intended change |\n|---|---|---|\n| `app\\Forms\\ExportForm.cs` | `Export()` | Mẫu riêng |\n| `app\\Forms\\Search.cs` | `Load()` | Tên đợt thi |\n\n### Out Of Scope\n\n- `app\\Common\\Engine.cs`\n' : '');
}

const tests = (first, second) => `# Test Cases\n\n## Test Cases\n\n| ID | AC | Priority | Executor | Preparation/Data | Steps | Expected | Status | Evidence |\n|---|---|---|---|---|---|---|---|---|\n| TC-01 | AC-01 | High | User | Một ca thi đã cấp giảng viên | Mở popup → bấm \`Xuất Excel\` | Đúng bố cục file mẫu | ${first} | |\n| TC-02 | AC-02 | High | User | Trường khác | Bấm \`Xuất Excel\` | Như hiện nay | ${second} | |\n| TC-03 | AC-01 | Medium | Agent | - | Chạy build | Mã thoát 0 | Passed | |\n`;

const D = 'Done', P = 'Pending', READY = 'Ready for approval', AGREED = '| Confirmed | [x] | |', NOT_RUN = 'Suggested/Not run';

module.exports = function writeSample(root) {
  fs.rmSync(root, { recursive: true, force: true });
  const write = (file, text) => {
    const full = path.join(root, file);
    fs.mkdirSync(path.dirname(full), { recursive: true });
    fs.writeFileSync(full, text);
    return full;
  };
  const issue = (key, files, days) => Object.entries(files).forEach(([name, text]) => {
    const file = write(`TASK/issues/${key.split('-')[0]}/${key}/${name}`, text);
    const at = new Date(Date.now() - days * 86400000);
    fs.utimesSync(file, at, at);
  });

  write('AGENTS.md', '# Rules\n');
  ['00-workspace', '01-intake', '02-impact-analysis', '03-planning', '04-implementation', '05-verification'].forEach((x) => write(`TASK/prompts/${x}.md`, `# ${x}\n`));
  ['01-requirement', '02-analysis-and-plan', '03-execution-log'].forEach((x) => write(`TASK/ISSUE-001/${x}.md`, '# ISSUE-001\n'));

  issue('VLUM-118', { '01-requirement.md': requirement('[VLU] Cải thiện tốc độ tải bảng điểm', 'app'), '02-analysis-and-plan.md': plan([decision('DEC-01', 'Cách đánh STT khi in nhiều nhóm', '| Open | [ ] | |'), decision('DEC-02', 'Danh sách rỗng', '| Open | [x] | Báo rồi dừng |'), decision('MAP-01', 'Cột mã giảng viên', '| Confirmed | [ ] | Giữ cột cũ, chỉ đổi định dạng |')]), '03-execution-log.md': log('app', [D, D, D, 'Blocked by Human Gate', 'Pending approval', P]), '04-test-cases.md': tests(NOT_RUN, NOT_RUN) }, 4);
  issue('GDUM-115', { '01-requirement.md': requirement('[GDU] Bổ sung lọc theo khoa', 'app,web'), '02-analysis-and-plan.md': plan([decision('DEC-01', 'Phạm vi áp dụng', AGREED)], true), '03-execution-log.md': log('app,web', [D, D, D, READY, 'Pending approval', P], { hash: HASH }), '04-test-cases.md': tests(NOT_RUN, NOT_RUN) }, 2);
  issue('VLUM-106', { '01-requirement.md': requirement('[VLU] Sai tổng tín chỉ trên phiếu đăng ký', 'app'), '02-analysis-and-plan.md': plan([decision('DEC-01', 'Cách làm tròn', AGREED)], true), '03-execution-log.md': log('app', [D, D, D, READY, D, P], { hash: HASH, changed: '`app\\Forms\\ExportForm.cs` (+3/-1), `app\\Forms\\Other.cs` (+1/-0)', commands: [['Step 4', '`dotnet build app.sln`', '1', 'Failed', 'CS0103 ở `Export()`']] }), '04-test-cases.md': tests(NOT_RUN, NOT_RUN) }, 1);
  issue('DNTUM-112', { '01-requirement.md': requirement('[DNTU] Không gửi được email thông báo học phí', 'app'), '02-analysis-and-plan.md': plan([decision('DEC-01', 'Người nhận', AGREED)], true), '03-execution-log.md': log('app', [D, D, D, READY, D, P], { hash: HASH, changed: '`app\\Forms\\ExportForm.cs` (+3/-1)', commands: [['Step 4', '`dotnet build app.sln`', '0', 'Passed', '']] }), '04-test-cases.md': tests(NOT_RUN, NOT_RUN) }, 6);
  issue('HUFI-109', { '01-requirement.md': requirement('[HUFI] Lỗi xuất Excel danh sách lớp', 'app'), '02-analysis-and-plan.md': plan([], true), '03-execution-log.md': log('app', [D, D, D, READY, D, D], { hash: HASH }), '04-test-cases.md': tests('Passed (2026-01-07)', NOT_RUN) }, 3);
  issue('VLUM-103', { '01-requirement.md': requirement('[VLU] Không lưu được điểm thành phần', 'web'), '03-execution-log.md': log('web', [D, D, P, P, P, P]) }, 0);
  issue('HUFI-121', { '01-requirement.md': requirement('[HUFI] Phân quyền giảng viên chủ nhiệm', 'web'), '03-execution-log.md': '# Execution Log\n\nChưa có bảng trạng thái.\n' }, 9);
  issue('VLUM-127', { '01-requirement.md': requirement('[VLU] Trùng lịch thi khi đổi phòng', 'app'), '02-analysis-and-plan.md': plan([decision('DEC-01', 'Đổi phòng sau khi đã in lịch', AGREED)], true), '03-execution-log.md': logOfEight('app', [D, D, D, READY]), '04-test-cases.md': tests('Not run', 'Not run') }, 1);
  issue('GDUM-136', { '01-requirement.md': requirement('[GDU] API đồng bộ điểm với cổng thông tin', 'web'), '02-analysis-and-plan.md': plan([], true), '03-execution-log.md': logOfEight('web', [D, D, D, READY, D, 'Blocked'], 'AC-01 không đạt: `Export()` bỏ qua nhóm trống'), '04-test-cases.md': tests('Not run', 'Not run') }, 0);
  issue('DNTUM-124', { '01-requirement.md': requirement('[DNTU] Sửa chính tả trên biên lai', 'app'), '03-execution-log.md': log('app', [D, D, D, READY, D, D], { hash: HASH }) }, 30);

  const git = (repo, ...args) => execFileSync('git', ['-c', 'user.name=Sample', '-c', 'user.email=sample@example.local', '-c', 'core.autocrlf=false', ...args], { cwd: path.join(root, repo), stdio: 'ignore' });
  write('app/Forms/ExportForm.cs', 'public class ExportForm\n{\n    void Export()\n    {\n        engine.Export(grid);\n    }\n}\n');
  write('app/Forms/Search.cs', 'public class Search { }\n');
  write('app/Forms/Other.cs', 'public class Other { }\n');
  write('web/index.html', '<p>web</p>\n');
  ['app', 'web'].forEach((repo) => { git(repo, 'init', '-q', '-b', 'main'); git(repo, 'add', '.'); git(repo, 'commit', '-q', '-m', 'Start'); });
  write('app/Forms/Search.cs', 'public class Search { string period; }\n');
  git('app', 'commit', '-q', '-a', '-m', 'DNTUM-112: giữ tên đợt thi');
  write('app/Forms/ExportForm.cs', 'public class ExportForm\n{\n    void Export()\n    {\n        if (IsSchool) ExportOwn(grid);\n        else engine.Export(grid);\n    }\n}\n');
  write('app/Forms/Other.cs', 'public class Other { int x; }\n');
};
