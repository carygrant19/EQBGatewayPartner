const { createApp, reactive, ref, computed, onMounted, nextTick } = Vue;

const controller = createApp({
    setup() {
        const records = ref([]);
        const categories = ref([]);
        const authProviders = ref([]);
        const outboundAuthProfiles = ref([]);
        const clients = ref([]);
        const show_table = ref(false);
        const actionMode = ref("Add");
        const viewData = ref(null);
        const availableMethods = ['GET', 'POST', 'PUT', 'DELETE', 'PATCH', 'HEAD', 'OPTIONS'];
        const selectedMethods = ref([]);
        const clientToAdd = ref(null);
        const selectedDays = ref([]);

        const tabErrors = reactive({
            basic: 0,
            inbound: 0,
            outbound: 0,
            transform: 0,
            resilience: 0,
            traffic: 0
        });

        const totalErrors = computed(() => {
            return tabErrors.basic + tabErrors.inbound + tabErrors.outbound +
                tabErrors.transform + tabErrors.resilience + tabErrors.traffic;
        });

        const parsedViewMethods = computed(() => {
            if (!viewData.value) return [];
            const source = viewData.value.allowedMethods || viewData.value.upstreamHttpMethod || "GET";
            return source.replace(/\|/g, ',').split(',').map(m => m.trim().toUpperCase()).filter(m => m);
        });

        const params = reactive({
            pageNum: 1, pageSize: 10, sortColumn: "Name", descending: false, filters: []
        });

        const search = reactive({ keyword: "" });
        const disableControl = reactive({ code: false });

        const formData = reactive({
            id: "0",
            code: "",
            name: "",
            description: "",
            categoryId: null,
            authProviderId: null,
            outboundAuthProfileId: null,
            clientIds: [],
            isActive: true,
            isWebSocket: false,
            requireApiKey: true,
            isRequestEncrypted: false,
            isResponseEncrypted: false,
            enableCatchAll: false,
            upstreamBase: "",
            downstreamBase: "",
            upstreamPathTemplate: "",
            upstreamHttpMethod: "GET,POST",
            downstreamPathTemplate: "",
            downstreamScheme: "https",
            priority: 1,
            integrationType: "PROXY",
            stripPath: true,
            preserveHostHeader: false,
            allowedMethods: "GET,POST,PUT,DELETE",
            apiVersion: "v1",
            maxRetries: 0,
            retryDelayMs: 1000,
            enableCircuitBreaker: false,
            mockResponseCode: 200,
            mockResponseBody: '{\n  "message": "Mock Response Success"\n}',
            enableRateLimiting: false,
            rateLimit: 100,
            ratePeriodTimespan: 60,
            timeFrom: null,
            timeTo: null,
            dateFrom: null,
            dateTo: null,
            allowedDays: "",
            loadBalancingPolicy: null,
            timeoutSeconds: 30,
            enableCaching: false,
            cacheTtlSeconds: 60,
            targetHosts: [],
            ipRules: [],
            transforms: []
        });

        const normalizeId = (val) => {
            if (val === null || val === undefined) return null;
            return String(val);
        };

        const selectedClientObjects = computed(() => {
            if (!formData.clientIds || formData.clientIds.length === 0) return [];
            const selectedSet = new Set(formData.clientIds.map(normalizeId));
            return clients.value
                .filter(c => selectedSet.has(normalizeId(c.id ?? c.Id)))
                .map(c => ({
                    id: c.id ?? c.Id,
                    name: c.name ?? c.Name,
                    code: c.code ?? c.Code
                }));
        });

        const availableClientsToAdd = computed(() => {
            const selectedSet = new Set((formData.clientIds || []).map(normalizeId));
            return clients.value.filter(c => !selectedSet.has(normalizeId(c.id ?? c.Id)));
        });

        const AddClient = () => {
            if (!clientToAdd.value) return;
            const id = normalizeId(clientToAdd.value);
            if (!formData.clientIds.map(normalizeId).includes(id)) {
                formData.clientIds.push(clientToAdd.value);
            }
            clientToAdd.value = null;
        };

        const RemoveClient = (id) => {
            const target = normalizeId(id);
            formData.clientIds = formData.clientIds.filter(x => normalizeId(x) !== target);
        };

        const GetClientName = (id) => {
            if (!id) return '';
            const target = normalizeId(id);
            const found = clients.value.find(c => normalizeId(c.id ?? c.Id) === target);
            return found ? `${found.name ?? found.Name} (${found.code ?? found.Code})` : `Client #${id}`;
        };

        const getMethodBadgeClass = (method) => {
            switch (method) {
                case 'GET': return 'bg-success-subtle text-success border border-success-subtle';
                case 'POST': return 'bg-primary-subtle text-primary border border-primary-subtle';
                case 'PUT': return 'bg-warning-subtle text-dark border border-warning-subtle';
                case 'DELETE': return 'bg-danger-subtle text-danger border border-danger-subtle';
                case 'PATCH': return 'bg-info-subtle text-dark border border-info-subtle';
                case 'HEAD':
                case 'OPTIONS': return 'bg-secondary-subtle text-secondary border';
                default: return 'bg-light text-dark border';
            }
        };

        onMounted(() => {
            global.GetRecords = GetRecords;
            GetCategories();
            GetAuthProviders();
            GetOutboundAuthProfiles();
            GetClients();
            GetRecords();
        });

        const CleanPath = (path) => {
            if (!path) return "";
            return path.replace(/\/\{\*\*(catch-all|remainder)\}/gi, '')
                .replace(/\{\*\*(catch-all|remainder)\}/gi, '')
                .replace(/\/$/, '');
        };

        const GetCategories = async () => {
            try {
                const response = await ApiEndpointService.Categories();
                if (response.data) categories.value = response.data;
            } catch (error) {
                console.error("Failed to load categories", error);
            }
        };

        const GetAuthProviders = async () => {
            try {
                if (typeof AuthProviderService.All === 'function') {
                    const response = await AuthProviderService.All();
                    if (response.data) authProviders.value = response.data;
                }
            } catch (error) {
                console.error("Failed to load auth providers", error);
            }
        };

        const GetOutboundAuthProfiles = async () => {
            try {
                if (typeof OutboundAuthProfileService.All === 'function') {
                    const response = await OutboundAuthProfileService.All();
                    if (response.data) outboundAuthProfiles.value = response.data;
                }
            } catch (error) {
                console.error("Failed to load outbound auth profiles", error);
            }
        };

        const GetClients = async () => {
            try {
                if (typeof ClientService.All === 'function') {
                    const response = await ClientService.All();
                    if (response.data) clients.value = response.data;
                }
            } catch (error) {
                console.error("Failed to load clients", error);
            }
        };

        const GetRecords = async () => {
            $(".preloader").show();
            try {
                const result = await ApiEndpointService.Search(params);
                if (result.data && result.data.totalRecord > 0) {
                    records.value = result.data.data;
                    show_table.value = true;
                    if (params.pageNum > result.data.totalPage) {
                        params.pageNum = params.pageNum - 1;
                        initPages(result.data.totalPage);
                    } else if (result.data.totalPage > 1) {
                        initPages(result.data.totalPage);
                    }
                } else {
                    records.value = [];
                    show_table.value = false;
                    if ($('#sync-pagination').data("twbs-pagination")) {
                        $('#sync-pagination').twbsPagination('destroy');
                    }
                }
            } catch (error) {
                console.error(error);
            } finally {
                $('.preloader').fadeOut('slow');
            }
        };

        const ValidateTabs = () => {
            $('#dataForm').parsley().validate();

            const countErrorsInTab = (tabSelector) => {
                let errorCount = 0;
                $(tabSelector).find('input, select, textarea').each(function () {
                    const fieldInstance = $(this).parsley();
                    if (fieldInstance && fieldInstance.isValid() === false) {
                        errorCount++;
                    }
                });
                return errorCount;
            };

            tabErrors.basic = countErrorsInTab('#v-basic');
            if (selectedMethods.value.length === 0) tabErrors.basic++;

            tabErrors.inbound = countErrorsInTab('#v-inbound');
            tabErrors.outbound = formData.integrationType === 'PROXY' ? countErrorsInTab('#v-outbound') : 0;
            tabErrors.transform = formData.integrationType === 'PROXY' ? countErrorsInTab('#v-transform') : 0;
            tabErrors.resilience = countErrorsInTab('#v-resilience');
            tabErrors.traffic = countErrorsInTab('#v-traffic');

            return totalErrors.value === 0;
        };

        const ResetTabErrors = () => {
            tabErrors.basic = 0;
            tabErrors.inbound = 0;
            tabErrors.outbound = 0;
            tabErrors.transform = 0;
            tabErrors.resilience = 0;
            tabErrors.traffic = 0;
        };

        const Add = () => {
            if ($('#dataForm').parsley()) $('#dataForm').parsley().reset();
            actionMode.value = "Add";
            disableControl.code = false;
            ResetTabErrors();

            formData.id = "0";
            formData.code = "";
            formData.name = "";
            formData.description = "";
            formData.categoryId = categories.value.length > 0 ? (categories.value[0].id || categories.value[0].Id) : null;
            formData.authProviderId = null;
            formData.outboundAuthProfileId = null;
            formData.clientIds = [];
            formData.isActive = true;
            formData.isWebSocket = false;
            formData.requireApiKey = true;
            formData.isRequestEncrypted = false;
            formData.isResponseEncrypted = false;
            formData.enableCatchAll = false;
            formData.upstreamBase = "";
            formData.downstreamBase = "";
            formData.upstreamPathTemplate = "";
            formData.upstreamHttpMethod = "GET,POST";
            formData.downstreamPathTemplate = "";
            formData.downstreamScheme = "https";
            formData.priority = 1;
            formData.integrationType = "PROXY";
            formData.stripPath = true;
            formData.preserveHostHeader = false;
            formData.allowedMethods = "GET";
            formData.apiVersion = "v1";
            formData.maxRetries = 0;
            formData.retryDelayMs = 1000;
            formData.enableCircuitBreaker = false;
            formData.mockResponseCode = 200;
            formData.mockResponseBody = '{\n  "message": "Mock Response Success"\n}';
            formData.enableRateLimiting = false;
            formData.rateLimit = 100;
            formData.ratePeriodTimespan = 60;
            formData.timeFrom = null;
            formData.timeTo = null;
            formData.dateFrom = null;
            formData.dateTo = null;
            formData.allowedDays = "";
            formData.loadBalancingPolicy = null;
            formData.timeoutSeconds = 30;
            formData.enableCaching = false;
            formData.cacheTtlSeconds = 60;
            selectedMethods.value = ['GET'];

            formData.targetHosts = [{ host: "localhost", port: null, weight: 1, description: "Primary Host", healthCheckPath: "/health", isHealthy: true }];
            formData.ipRules = [];
            formData.transforms = [];
            selectedDays.value = [];
            clientToAdd.value = null;

            nextTick(() => {
                $('#v-basic-tab').tab('show');
            });
        };

        const Edit = (record) => {
            if ($('#dataForm').parsley()) $('#dataForm').parsley().reset();
            actionMode.value = "Edit";
            disableControl.code = true;
            ResetTabErrors();

            Object.assign(formData, record);
            formData.loadBalancingPolicy = record.loadBalancingPolicy || null;

            let rawClients = record.clientIds ?? record.ClientIds ?? [];
            if (Array.isArray(rawClients) && rawClients.length > 0 && typeof rawClients[0] === 'object') {
                formData.clientIds = rawClients.map(c => c.id ?? c.Id).filter(Boolean);
            } else {
                formData.clientIds = Array.isArray(rawClients) ? [...rawClients] : [];
            }

            formData.dateFrom = record.dateFrom ? record.dateFrom.split('T')[0] : (record.DateFrom ? record.DateFrom.split('T')[0] : null);
            formData.dateTo = record.dateTo ? record.dateTo.split('T')[0] : (record.DateTo ? record.DateTo.split('T')[0] : null);
            formData.timeFrom = record.timeFrom || record.TimeFrom || null;
            formData.timeTo = record.timeTo || record.TimeTo || null;

            const catchAllRegex = /\{\*\*(catch-all|remainder)\}/i;
            formData.enableCatchAll = catchAllRegex.test(record.upstreamPathTemplate || "");
            formData.upstreamBase = CleanPath(record.upstreamPathTemplate);
            formData.downstreamBase = CleanPath(record.downstreamPathTemplate);

            const stringSource = record.allowedMethods || record.upstreamHttpMethod || "GET,POST";
            selectedMethods.value = stringSource
                .replace(/\|/g, ',')
                .split(',')
                .map(m => m.trim().toUpperCase())
                .filter(m => m);

            selectedDays.value = record.allowedDays ? record.allowedDays.split(',') : [];

            formData.targetHosts = (record.targetHosts ? [...record.targetHosts] : []).map(h => ({
                ...h,
                port: (!h.port || h.port === 0) ? null : h.port
            }));

            formData.ipRules = record.ipRules ? [...record.ipRules] : [];
            formData.transforms = record.transforms ? [...record.transforms] : [];
            clientToAdd.value = null;

            nextTick(() => {
                $('#v-basic-tab').tab('show');
            });
        };

        const View = (record) => {
            viewData.value = { ...record };
            nextTick(() => {
                $('#viewModal').modal('show');
            });
        };

        const Save = async () => {
            let upBase = formData.upstreamBase ? formData.upstreamBase.replace(/\/$/, '') : "";
            let downBase = formData.downstreamBase ? formData.downstreamBase.replace(/\/$/, '') : "";

            if (formData.enableCatchAll) {
                formData.upstreamPathTemplate = upBase + "/{**catch-all}";
                formData.downstreamPathTemplate = downBase + "/{**catch-all}";
            } else {
                formData.upstreamPathTemplate = upBase;
                formData.downstreamPathTemplate = downBase;
            }

            const isValid = ValidateTabs();
            if (!isValid) {
                let errorMessages = [];
                if (tabErrors.basic > 0) errorMessages.push(`<b>General & Routing</b>: ${tabErrors.basic} field(s)`);
                if (tabErrors.inbound > 0) errorMessages.push(`<b>Inbound Auth</b>: ${tabErrors.inbound} field(s)`);
                if (tabErrors.outbound > 0) errorMessages.push(`<b>Outbound & Targets</b>: ${tabErrors.outbound} field(s)`);
                if (tabErrors.transform > 0) errorMessages.push(`<b>Header Transforms</b>: ${tabErrors.transform} field(s)`);
                if (tabErrors.resilience > 0) errorMessages.push(`<b>Resilience & Mock</b>: ${tabErrors.resilience} field(s)`);
                if (tabErrors.traffic > 0) errorMessages.push(`<b>Traffic & Schedule</b>: ${tabErrors.traffic} field(s)`);

                swal.fire({
                    icon: 'warning',
                    title: 'Incomplete Configuration',
                    html: `Please complete required fields before saving:<br/><br/>${errorMessages.join('<br/>')}`
                });
                return;
            }

            formData.allowedMethods = selectedMethods.value.join(',');
            formData.upstreamHttpMethod = selectedMethods.value.join(',');
            formData.allowedDays = selectedDays.value.join(',');
            $(".preloader").show();
            try {
                const result = await ApiEndpointService.Save(formData);
                if (result.data.status === 'SUCCESS') {
                    $('#formModal').modal('hide');
                    swal.fire({ text: result.data.message, icon: "success" });
                    GetRecords();
                } else {
                    swal.fire({ icon: 'error', title: 'Oops...', text: result.data.message });
                }
            } catch (error) {
                swal.fire({ icon: 'error', title: 'Error', text: 'An unexpected error occurred while saving route.' });
            } finally {
                $('.preloader').fadeOut('slow');
            }
        };

        const Search = () => {
            params.filters = [];
            params.pageNum = 1;
            if (search.keyword.trim() !== "") {
                params.filters.push({ "Property": "Name", "Value": search.keyword.trim(), "Operator": "Contains" });
            }
            GetRecords();
        };

        const Publish = async () => {
            const popup = await swal.fire({
                title: "Publish Changes to Gateway?",
                text: "This will push all pending database configurations live to the Proxy Gateway and flush active RAM caches.",
                icon: "question",
                showCancelButton: true,
                confirmButtonColor: '#198754',
                cancelButtonColor: '#6c757d',
                confirmButtonText: 'Yes, Publish Live!'
            });

            if (popup.value) {
                $(".preloader").show();
                try {
                    const result = await ApiEndpointService.Publish();
                    if (result.data && result.data.status === 'SUCCESS') {
                        swal.fire({ text: result.data.message, icon: "success" });
                        GetRecords();
                    } else {
                        swal.fire({ icon: 'error', title: 'Publish Failed', text: result.data ? result.data.message : 'Failed to publish route configurations.' });
                    }
                } catch (error) {
                    swal.fire({ icon: 'error', title: 'Error', text: 'An unexpected error occurred while publishing configuration.' });
                } finally {
                    $('.preloader').fadeOut('slow');
                }
            }
        };

        const KeyPress_Search = (e) => { if (e.which === 13) Search(); };

        const Delete = async (data) => {
            const popup = await swal.fire({
                title: "Are you sure?",
                text: "Disable this endpoint proxy route?",
                icon: "warning",
                showCancelButton: true,
                confirmButtonColor: '#3085d6',
                cancelButtonColor: '#d33',
                confirmButtonText: 'Yes, disable it!'
            });
            if (popup.value) {
                $(".preloader").show();
                try {
                    const result = await ApiEndpointService.Delete(data.id);
                    if (result.data !== '' && result.data.status === 'SUCCESS') {
                        swal.fire({ text: "Route disabled!", icon: "success" });
                        GetRecords();
                    }
                } finally {
                    $('.preloader').fadeOut('slow');
                }
            }
        };

        const Restore = async (data) => {
            const popup = await swal.fire({
                title: "Are you sure?",
                text: "Reactivate this endpoint route?",
                icon: "warning",
                showCancelButton: true,
                confirmButtonColor: '#3085d6',
                cancelButtonColor: '#d33',
                confirmButtonText: 'Yes, reactivate!'
            });
            if (popup.value) {
                $(".preloader").show();
                try {
                    const result = await ApiEndpointService.Restore(data.id);
                    if (result.data !== '' && result.data.status === 'SUCCESS') {
                        swal.fire({ text: "Route reactivated!", icon: "success" });
                        GetRecords();
                    }
                } finally {
                    $('.preloader').fadeOut('slow');
                }
            }
        };

        const AddTargetHost = () => {
            formData.targetHosts.push({ host: "localhost", port: null, weight: 1, description: "", healthCheckPath: "/health", isHealthy: true });
            nextTick(() => ValidateTabs());
        };

        const RemoveTargetHost = (index) => {
            formData.targetHosts.splice(index, 1);
            nextTick(() => ValidateTabs());
        };

        const AddIpRule = () => {
            formData.ipRules.push({ ipAddressOrRange: "127.0.0.1", ruleType: "Allow", description: "" });
            nextTick(() => ValidateTabs());
        };

        const RemoveIpRule = (index) => {
            formData.ipRules.splice(index, 1);
            nextTick(() => ValidateTabs());
        };

        const AddTransform = () => {
            formData.transforms.push({ transformPhase: "Request", action: "Add", headerName: "", headerValue: "" });
            nextTick(() => ValidateTabs());
        };

        const RemoveTransform = (index) => {
            formData.transforms.splice(index, 1);
            nextTick(() => ValidateTabs());
        };

        const ActionModeIcon = () => actionMode.value === 'Add' ? 'fa-plus-circle' : 'fa-edit';

        return {
            actionMode,
            pageSizeArray,
            params,
            show_table,
            disableControl,
            search,
            formData,
            records,
            categories,
            authProviders,
            outboundAuthProfiles,
            clients,
            selectedDays,
            availableMethods,
            selectedMethods,
            clientToAdd,
            selectedClientObjects,
            availableClientsToAdd,
            getMethodBadgeClass,
            tabErrors,
            totalErrors,
            viewData,
            parsedViewMethods,
            ItemCountChange: () => ItemCountChange(Search),
            Sort: (col) => Sort(col, GetRecords),
            SortClass: (col) => SortClass(col),
            Search,
            KeyPress_Search,
            ActionModeIcon,
            Add,
            Edit,
            View,
            Delete,
            Save,
            Restore,
            Publish,
            AddClient,
            RemoveClient,
            GetClientName,
            AddTargetHost,
            RemoveTargetHost,
            AddIpRule,
            RemoveIpRule,
            AddTransform,
            RemoveTransform
        };
    }
});

controller.mount('#controller');